using System.Text;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

public class EnvFileTest
{
    [Fact]
    public void Set_PreservesBomCommentsExportSpacingQuotesAndLineEndings()
    {
        const string text = "\uFEFF# comment\r\n  export DB_KEY = 'old=value # literal'  # keep\r\nOTHER=123";
        var file = new EnvFile(Encoding.UTF8.GetBytes(text));
        Assert.Equal("old=value # literal", file.Get("DB_KEY"));
        Assert.Equal(["DB_KEY", "OTHER"], file.Keys);
        Assert.Equal(text.Replace("old=value # literal", "new # ="), Encoding.UTF8.GetString(file.Set("DB_KEY", "new # =")));
        Assert.Equal(text + "\r\nEMPTY=", Encoding.UTF8.GetString(file.Set("EMPTY", "")));
    }

    [Fact]
    public void Set_LeavesASeparatorBeforeAnInlineCommentOnAnEmptyValue()
    {
        var file = new EnvFile("KEY= # keep"u8.ToArray());
        Assert.Equal("KEY= value # keep", Encoding.UTF8.GetString(file.Set("KEY", "value")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" x=y#z ")]
    [InlineData("quote \" slash \\ tab\t")]
    [InlineData("$HOME")]
    [InlineData("it's [secret] #1")]
    [InlineData("комментарий")]
    public void AddedAndUpdatedValuesRoundTrip(string value)
    {
        var added = new EnvFile(new EnvFile([]).Set("KEY", value));
        Assert.Equal(value, added.Get("KEY"));
        var updated = new EnvFile(new EnvFile("KEY=before # keep\n"u8.ToArray()).Set("KEY", value));
        Assert.Equal(value, updated.Get("KEY"));
    }

    [Fact]
    public void DuplicateKeys_OnlyChangeLastAssignment()
    {
        var file = new EnvFile("KEY=first\nKEY=last\n"u8.ToArray());
        Assert.Equal("last", file.Get("KEY"));
        Assert.Equal("KEY=first\nKEY=edited\n", Encoding.UTF8.GetString(file.Set("KEY", "edited")));
    }

    [Fact]
    public void RejectsMalformedContentWithoutEchoingIt()
    {
        foreach (byte[] bytes in new byte[][] { [255], "INVALID\0"u8.ToArray(), "KEY=\"hidden\nNEXT=1"u8.ToArray() })
        {
            var error = Assert.Throws<InvalidDataException>(() => new EnvFile(bytes));
            Assert.DoesNotContain("hidden", error.Message);
        }
    }
}
