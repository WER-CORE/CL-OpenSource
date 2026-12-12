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

    [Fact]
    public void ListEntries_FiltersBySearchQuery_PreservingFoldersFirstOrder()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-search-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir, "SodiumConfigs"));
            Directory.CreateDirectory(Path.Combine(tempDir, "OtherDir"));
            File.WriteAllText(Path.Combine(tempDir, "sodium-fabric.jar"), "1");
            File.WriteAllText(Path.Combine(tempDir, "iris-mc.jar"), "2");

            IReadOnlyList<FileBrowserEntry> filtered = GamepadFileBrowserLogic.ListEntries(
                tempDir,
                foldersOnly: false,
                allowedExtensions: null,
                searchQuery: "SODIUM");

            Assert.Equal(2, filtered.Count);
            Assert.Equal("SodiumConfigs", filtered[0].Name);
            Assert.True(filtered[0].IsDirectory);
            Assert.Equal("sodium-fabric.jar", filtered[1].Name);
            Assert.False(filtered[1].IsDirectory);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void FileOperations_CreateRenameCopyDelete_ValidateAndExecuteSafely()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-fileops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            FileOperationResult badCreate = GamepadFileBrowserLogic.CreateDirectory(tempDir, "..");
            Assert.False(badCreate.Success);

            FileOperationResult createA = GamepadFileBrowserLogic.CreateDirectory(tempDir, "FolderA");
            Assert.True(createA.Success);
            Assert.True(Directory.Exists(createA.ResultPath!));

            Assert.False(GamepadFileBrowserLogic.CreateDirectory(tempDir, "FolderA").Success);

            string fileInA = Path.Combine(createA.ResultPath!, "config.json");
            File.WriteAllText(fileInA, "{\"enabled\":true}");

            FileOperationResult renameFile = GamepadFileBrowserLogic.RenameEntry(fileInA, "settings.json");
            Assert.True(renameFile.Success);
            Assert.True(File.Exists(renameFile.ResultPath!));
            Assert.False(File.Exists(fileInA));

            FileOperationResult createB = GamepadFileBrowserLogic.CreateDirectory(tempDir, "FolderB");
            Assert.True(createB.Success);

            FileOperationResult copyIntoB = GamepadFileBrowserLogic.CopyEntry(createA.ResultPath!, createB.ResultPath!);
            Assert.True(copyIntoB.Success);
            Assert.True(File.Exists(Path.Combine(createB.ResultPath!, "FolderA", "settings.json")));

            Assert.False(GamepadFileBrowserLogic.CopyEntry(createA.ResultPath!, createA.ResultPath!).Success);
            Assert.False(GamepadFileBrowserLogic.CopyEntry(createA.ResultPath!, createB.ResultPath!).Success);

            FileOperationResult deleteB = GamepadFileBrowserLogic.DeleteEntry(createB.ResultPath!);
            Assert.True(deleteB.Success);
            Assert.False(Directory.Exists(createB.ResultPath!));

            string root = Path.GetPathRoot(tempDir)!;
            Assert.False(GamepadFileBrowserLogic.DeleteEntry(root).Success);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void TextPreview_SupportsTextExtensionsWithinLimit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cl-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string logFile = Path.Combine(tempDir, "latest.log");
            string ymlFile = Path.Combine(tempDir, "paper.yml");
            string mcmetaFile = Path.Combine(tempDir, "pack.mcmeta");
            string mdFile = Path.Combine(tempDir, "README.md");
            string jarFile = Path.Combine(tempDir, "mod.jar");
            string bigFile = Path.Combine(tempDir, "huge.txt");

            File.WriteAllText(logFile, "hello log");
            File.WriteAllText(ymlFile, "version: 1");
            File.WriteAllText(mcmetaFile, "{\"pack\":{}}");
            File.WriteAllText(mdFile, "# notes");
            File.WriteAllText(jarFile, "binary");
            File.WriteAllText(bigFile, new string('x', (int)GamepadFileBrowserLogic.DefaultMaxPreviewBytes + 10));

            Assert.True(GamepadFileBrowserLogic.IsPreviewableTextFile(logFile));
            Assert.Equal("hello log", GamepadFileBrowserLogic.ReadTextPreview(logFile));
            Assert.True(GamepadFileBrowserLogic.IsPreviewableTextFile(ymlFile));
            Assert.True(GamepadFileBrowserLogic.IsPreviewableTextFile(mcmetaFile));
            Assert.True(GamepadFileBrowserLogic.IsPreviewableTextFile(mdFile));

            Assert.False(GamepadFileBrowserLogic.IsPreviewableTextFile(jarFile));
            Assert.Null(GamepadFileBrowserLogic.ReadTextPreview(jarFile));

            Assert.False(GamepadFileBrowserLogic.IsPreviewableTextFile(bigFile));
            Assert.Null(GamepadFileBrowserLogic.ReadTextPreview(bigFile));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
