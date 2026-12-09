using System;
using System.Collections.Generic;
using System.IO;
using CL.Core.Input;
using Xunit;

namespace CL.Core.Tests;

public class GamepadFileBrowserLogicTests
{
    [Fact]
    public void ParseAllowedExtensions_HandlesPatternsAndWildcards()
    {
        HashSet<string> imageExts = GamepadFileBrowserLogic.ParseAllowedExtensions(new[] { "*.png;*.jpg", ".jpeg" });
        Assert.True(GamepadFileBrowserLogic.MatchesAllowedExtensions("icon.PNG", imageExts));
        Assert.True(GamepadFileBrowserLogic.MatchesAllowedExtensions("bg.jpg", imageExts));
        Assert.True(GamepadFileBrowserLogic.MatchesAllowedExtensions("photo.jpeg", imageExts));
        Assert.False(GamepadFileBrowserLogic.MatchesAllowedExtensions("mod.jar", imageExts));

        HashSet<string> allExts = GamepadFileBrowserLogic.ParseAllowedExtensions(new[] { "*.zip", "*.*" });
        Assert.Empty(allExts);
        Assert.True(GamepadFileBrowserLogic.MatchesAllowedExtensions("anything.txt", allExts));
    }

    [Fact]
    public void ListEntries_SortsDirectoriesFirstAndFiltersFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-filebrowser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "beta-dir"));
            Directory.CreateDirectory(Path.Combine(tempDir, "alpha-dir"));
            File.WriteAllText(Path.Combine(tempDir, "pack.mrpack"), "1");
            File.WriteAllText(Path.Combine(tempDir, "archive.zip"), "2");
            File.WriteAllText(Path.Combine(tempDir, "notes.txt"), "3");

            HashSet<string> allowed = GamepadFileBrowserLogic.ParseAllowedExtensions(new[] { "*.zip", "*.mrpack" });
            IReadOnlyList<FileBrowserEntry> entries = GamepadFileBrowserLogic.ListEntries(tempDir, foldersOnly: false, allowed);

            Assert.Equal(4, entries.Count);
            Assert.Equal("alpha-dir", entries[0].Name);
            Assert.True(entries[0].IsDirectory);
            Assert.Equal("beta-dir", entries[1].Name);
            Assert.True(entries[1].IsDirectory);
            Assert.Equal("archive.zip", entries[2].Name);
            Assert.False(entries[2].IsDirectory);
            Assert.Equal("pack.mrpack", entries[3].Name);
            Assert.False(entries[3].IsDirectory);

            IReadOnlyList<FileBrowserEntry> foldersOnly = GamepadFileBrowserLogic.ListEntries(tempDir, foldersOnly: true, allowed);
            Assert.Equal(2, foldersOnly.Count);
            Assert.All(foldersOnly, item => Assert.True(item.IsDirectory));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void GetParentDirectory_And_BuildSavePath_BehaveCorrectly()
    {
        string root = Path.GetPathRoot(Path.GetTempPath())!;
        string nested = Path.Combine(root, "cl-test-folder", "nested");
        Assert.Equal(Path.Combine(root, "cl-test-folder"), GamepadFileBrowserLogic.GetParentDirectory(nested));
        Assert.Null(GamepadFileBrowserLogic.GetParentDirectory(root));

        string appended = GamepadFileBrowserLogic.BuildSavePath(nested, "backup_world", "zip");
        Assert.Equal(Path.Combine(nested, "backup_world.zip"), appended);

        string preserved = GamepadFileBrowserLogic.BuildSavePath(nested, "backup_world.mrpack", ".zip");
        Assert.Equal(Path.Combine(nested, "backup_world.mrpack"), preserved);
    }
}
