using OAuth2.Data;

namespace OAuth2.Abstractions.Tests.Data;

public sealed class ApplicationClientIdsTests
{
    [Fact]
    public void Create_SeparatesOwnerGenerationsAndOwnerKinds()
    {
        var personal = ApplicationClientIds.Create("first", "portal", false);
        Assert.NotEqual(personal, ApplicationClientIds.Create("second", "portal", false));
        Assert.NotEqual(personal, ApplicationClientIds.Create("first", "portal", true));
        Assert.Equal(personal, ApplicationClientIds.Create("first", "portal", false));
    }

    [Fact]
    public void Create_EncodesSubjectWithoutAmbiguousDelimiters()
    {
        var id = ApplicationClientIds.Create("a:b/+==", "portal:child", true);
        Assert.StartsWith("o:", id);
        Assert.EndsWith(":portal:child", id);
        Assert.DoesNotContain("/", id);
        Assert.DoesNotContain("+", id);
        Assert.NotEqual(id, ApplicationClientIds.Create("a", "b/+==:portal:child", true));
    }

    [Fact]
    public void Create_FitsStorageAtMaximumInputLengths()
    {
        var id = ApplicationClientIds.Create(new string('a', 128), new string('b', 128), false);
        Assert.True(id.Length <= 320);
    }
}
