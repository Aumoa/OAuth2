using OAuth2.DataTransfer;

namespace OAuth2.Abstractions.Tests.DataTransfer;

public sealed class RegisterFormTests
{
    [Theory]
    [InlineData("Abcdefg1!")]
    [InlineData("abcdefghi1!")]
    [InlineData("ABCDEFGHI1!")]
    [InlineData("Abcdefghij!")]
    [InlineData("Abcdefghi1 ")]
    [InlineData("Abcdefghi1\n")]
    [InlineData("Abcdefghi1한")]
    [InlineData("Abcdefghi１!")]
    [InlineData("Abcdef1😀")]
    public void Verify_RejectsPasswordsOutsidePolicy(string password)
    {
        var form = CreateForm(password);

        Assert.False(form.Verify(out var error));
        Assert.StartsWith("body.password", error);
    }

    [Theory]
    [InlineData("Abcdefgh1!")]
    [InlineData("Abcdefghi1!longer")]
    [InlineData("Abcdefgh1_")]
    [InlineData("Abcdefgh1😀")]
    public void Verify_AcceptsPasswordsMeetingPolicy(string password)
    {
        Assert.True(CreateForm(password).Verify(out var error));
        Assert.Null(error);
    }

    private static RegisterForm CreateForm(string password) => new()
    {
        Id = "example-user",
        Password = password,
        FullName = "Example User",
        Email = "user@example.com"
    };

    [Fact]
    public void Verify_RejectsOrganizationOwnerNamespace()
    {
        var form = new RegisterForm
        {
            Id = "organization:internal-owner",
            Password = "password",
            FullName = "Example User",
            Email = "user@example.com"
        };

        Assert.False(form.Verify(out var error));
        Assert.Equal("body.id is reserved", error);
    }
}
