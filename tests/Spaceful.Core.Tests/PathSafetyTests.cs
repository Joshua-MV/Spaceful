using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Tests;

public class PathSafetyTests
{
    [Theory]
    [InlineData(@"C:\Users\a\..\b", @"C:\Users\b")]
    [InlineData(@"C:\Users\a\.\b\", @"C:\Users\a\b")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"\\?\C:\Data\x", @"C:\Data\x")]
    [InlineData(@"C:/Data/x", @"C:\Data\x")]
    public void Normalizes_traversal_and_separators(string input, string expected)
    {
        Assert.True(PathSafety.TryNormalize(input, out var n));
        Assert.Equal(expected, n, ignoreCase: true);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:relative")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume1")]
    [InlineData(@"\??\C:\Windows")]
    [InlineData("C:\\bad\"quote")]
    [InlineData(@"C:\file.txt:hidden-stream")]
    public void Rejects_invalid_or_dangerous_paths(string? input)
    {
        Assert.False(PathSafety.TryNormalize(input, out _));
    }

    [Fact]
    public void Containment_is_segment_aware()
    {
        Assert.True(PathSafety.IsSameOrWithin(@"C:\foo\bar", @"C:\foo"));
        Assert.True(PathSafety.IsSameOrWithin(@"C:\FOO", @"c:\foo\"));
        Assert.False(PathSafety.IsSameOrWithin(@"C:\foobar", @"C:\foo"));
        Assert.False(PathSafety.IsSameOrWithin(@"C:\foo\..\other", @"C:\foo"));
        Assert.True(PathSafety.IsStrictlyWithin(@"C:\foo\a", @"C:\foo"));
        Assert.False(PathSafety.IsStrictlyWithin(@"C:\foo", @"C:\foo"));
    }

    [Fact]
    public void Detects_drive_roots()
    {
        Assert.True(PathSafety.IsDriveRoot(@"C:\"));
        Assert.True(PathSafety.IsDriveRoot(@"D:"[..2] + @"\"));
        Assert.False(PathSafety.IsDriveRoot(@"C:\Users"));
    }

    [Theory]
    [InlineData("Images", true)]
    [InlineData("..", false)]
    [InlineData(@"a\b", false)]
    [InlineData("a/b", false)]
    [InlineData("", false)]
    [InlineData("bad:name", false)]
    public void Safe_names(string name, bool expected) => Assert.Equal(expected, PathSafety.IsSafeName(name));
}

public class ProtectedLocationsTests
{
    [Fact]
    public void Windows_and_program_files_are_protected()
    {
        var p = ProtectedLocations.Default;
        Assert.True(p.IsProtected(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Assert.True(p.IsProtected(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "kernel32.dll")));
        Assert.True(p.IsProtected(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Anything", "x.exe")));
        Assert.True(p.IsProtected(@"C:\$Recycle.Bin\S-1-5"));
        Assert.True(p.IsProtected(@"C:\System Volume Information"));
        Assert.True(p.IsProtected(@"C:\"));
    }

    [Fact]
    public void Profile_root_is_protected_but_its_content_is_not()
    {
        var p = ProtectedLocations.Default;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(p.IsProtected(profile));
        Assert.False(p.IsProtected(Path.Combine(profile, "Documents", "report.pdf")));
        Assert.True(p.IsProtected(Path.Combine(profile, "AppData", "Local", "x.db")));
    }

    [Fact]
    public void Default_skips_cover_appdata()
    {
        var p = ProtectedLocations.Default;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(p.ShouldSkipByDefault(Path.Combine(profile, "AppData", "Roaming")));
        Assert.False(p.ShouldSkipByDefault(Path.Combine(profile, "Downloads")));
        Assert.False(p.ShouldSkipByDefault(@"C:\"));
    }
}
