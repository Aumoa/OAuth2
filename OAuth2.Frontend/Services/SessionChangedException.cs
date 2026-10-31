namespace OAuth2.Services;

internal sealed class SessionChangedException() : Exception(
    "The browser session changed during sign-in. Refresh the page and try again.");
