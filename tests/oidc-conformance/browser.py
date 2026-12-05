"""Drive the official runner's interactive OP tests with a local headless Edge."""

import base64
import os
import queue
import re
import subprocess
import sys
import threading
from urllib.parse import parse_qsl, urlsplit

import httpx
from playwright.sync_api import Error, sync_playwright

PROVIDER = "https://frontend:8443"
SUITE = "https://nginx:8443"
MODULE_CREATED = re.compile(r"Created test module, new id: (\w+)")


def origin(url):
    parts = urlsplit(url)
    return f"{parts.scheme}://{parts.netloc}"


def visit(page, url, method):
    if origin(url) not in (PROVIDER, SUITE):
        raise ValueError("The local browser can only visit the test provider and Suite.")
    if method == "GET":
        response = page.goto(url, wait_until="domcontentloaded")
    elif method == "POST":
        parts = urlsplit(url)
        action = parts._replace(query="", fragment="").geturl()
        with page.expect_navigation(wait_until="domcontentloaded") as navigation:
            page.evaluate(
                """({action, fields}) => {
                    const form = document.createElement('form');
                    form.method = 'post';
                    form.action = action;
                    for (const [name, value] of fields) {
                        const input = document.createElement('input');
                        input.type = 'hidden';
                        input.name = name;
                        input.value = value;
                        form.append(input);
                    }
                    document.body.append(form);
                    HTMLFormElement.prototype.submit.call(form);
                }""",
                {"action": action, "fields": parse_qsl(parts.query, keep_blank_values=True)},
            )
        response = navigation.value
    else:
        raise ValueError(f"Unsupported Suite navigation method {method}")

    if origin(page.url) == PROVIDER and urlsplit(page.url).path == "/login":
        remembered = page.locator(".remembered-account").first
        page.locator("#id, .remembered-account, [role=alert]").first.wait_for()
        if remembered.is_visible():
            remembered.click()
        if page.locator("#id").is_visible():
            page.locator("#id").fill(os.environ["OIDC_TEST_ACCOUNT"])
            page.locator("form button[type=submit]").click()
        if origin(page.url) == PROVIDER:
            page.locator("#password").fill(os.environ["OIDC_TEST_PASSWORD"])
            consent = page.locator(".offline-consent input")
            if consent.is_visible():
                consent.check()
            page.locator("form button[type=submit]").click()
    if origin(page.url) == SUITE and "/callback" in urlsplit(page.url).path:
        page.locator("#submission_complete").wait_for(state="attached")
    return response


def upload_error_evidence(api, page, module_id):
    images_url = f"log/{module_id}/images"
    for entry in api.get(images_url).raise_for_status().json():
        if entry.get("upload") and not entry.get("img"):
            image = base64.b64encode(page.screenshot()).decode("ascii")
            api.post(
                f"{images_url}/{entry['upload']}",
                content="data:image/png;base64," + image,
                headers={"Content-Type": "text/plain"},
            ).raise_for_status()
            print(f"Browser [{module_id}]: attached the provider error page for review.", flush=True)


def serve_module(api, browser, module_id, superseded):
    with browser.new_context(ignore_https_errors=True) as context:
        page = context.new_page()
        page.set_default_timeout(12000)
        page.route("**/*", lambda request: request.continue_()
                   if origin(request.request.url) in (PROVIDER, SUITE) else request.abort())
        while not superseded.is_set():
            status = api.get(f"info/{module_id}").raise_for_status().json()["status"]
            if status in ("FINISHED", "INTERRUPTED", "UNKNOWN"):
                return
            response = api.get(f"runner/{module_id}")
            if response.status_code == 404:
                page.wait_for_timeout(200)
                continue
            pending = response.raise_for_status().json().get("browser", {}).get("urlsWithMethod", [])
            for request in pending:
                url = request["url"]
                api.post(f"runner/browser/{module_id}/visit", params={"url": url}).raise_for_status()
                try:
                    response = visit(page, url, request["method"])
                    if response and response.status >= 400 and origin(page.url) == PROVIDER:
                        upload_error_evidence(api, page, module_id)
                except Error as error:
                    print(f"Browser [{module_id}]: {error}", flush=True)
            # Pump Playwright events so SPA navigations and callback requests continue.
            page.wait_for_timeout(200)


def main():
    modules = queue.Queue()
    with sync_playwright() as playwright, httpx.Client(
        base_url=os.environ["CONFORMANCE_SERVER"] + "api/", verify=False, timeout=10,
    ) as api:
        browser = playwright.chromium.launch(channel="msedge", args=[
            "--no-proxy-server",
            "--host-resolver-rules=MAP frontend 127.0.0.1:19443, MAP nginx 127.0.0.1:18443",
        ])
        process = subprocess.Popen(
            [sys.executable, "-u", *sys.argv[1:]], stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT, text=True, encoding="utf-8",
        )

        def read_output():
            previous = None
            for line in process.stdout:
                print(line, end="", flush=True)
                if match := MODULE_CREATED.search(line):
                    if previous is not None:
                        previous.set()
                    previous = threading.Event()
                    modules.put((match[1], previous))
            if previous is not None:
                previous.set()
            modules.put(None)

        reader = threading.Thread(target=read_output, daemon=True)
        reader.start()
        try:
            while (module := modules.get()) is not None:
                serve_module(api, browser, *module)
            return process.wait()
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait()
            reader.join()


if __name__ == "__main__":
    sys.exit(main())
