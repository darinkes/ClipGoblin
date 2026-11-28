using System.Text;
using ClipGoblin.Core;

namespace ClipGoblin.Tests;

public class ReplayFolderLocatorTests
{
    [Fact]
    public void Decodes_null_terminated_utf16_registry_value()
    {
        var raw = Encoding.Unicode.GetBytes(@"C:\Users\stefa\Videos" + "\0");
        Assert.Equal(@"C:\Users\stefa\Videos", ReplayFolderLocator.DecodeUtf16Path(raw));
    }

    [Fact]
    public void Ignores_garbage_after_the_terminator()
    {
        var raw = Encoding.Unicode.GetBytes(@"D:\Clips" + "\0" + "leftover");
        Assert.Equal(@"D:\Clips", ReplayFolderLocator.DecodeUtf16Path(raw));
    }

    [Fact]
    public void Handles_missing_terminator_and_non_ascii_paths()
    {
        var raw = Encoding.Unicode.GetBytes(@"E:\Aufnahmen\Spiele ä ö ü");
        Assert.Equal(@"E:\Aufnahmen\Spiele ä ö ü", ReplayFolderLocator.DecodeUtf16Path(raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    [InlineData("   \0")]
    public void Empty_values_yield_null(string value)
    {
        Assert.Null(ReplayFolderLocator.DecodeUtf16Path(Encoding.Unicode.GetBytes(value)));
    }

    [Fact]
    public void Existing_user_override_wins()
    {
        var dir = Directory.CreateTempSubdirectory("clipgoblin-test").FullName;
        try
        {
            var result = ReplayFolderLocator.Resolve(dir);
            Assert.Equal(new ReplayFolder(dir, ReplayFolderSource.UserSetting), result);
        }
        finally { Directory.Delete(dir); }
    }

    [Fact]
    public void Missing_user_override_falls_back()
    {
        var result = ReplayFolderLocator.Resolve(@"Z:\does\not\exist\" + Guid.NewGuid());
        Assert.NotEqual(ReplayFolderSource.UserSetting, result.Source);
    }
}
