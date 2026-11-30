using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using CL.Core.Services;
using Xunit;

namespace CL.Core.Tests
{
    public class WorldBackupServiceTests
    {
        [Fact]
        public async Task RestoreWorldBackupAsync_WhenMovingCurrentWorldFails_PreservesExistingFiles()
        {
            string root = Path.Combine(Path.GetTempPath(), $"cl-world-restore-{Guid.NewGuid():N}");
            // The world name fits in a directory entry, but adding the _OLD_ suffix and ticks does not.
            string worldName = new string('w', 240);
            string savesFolder = Path.Combine(root, "saves");
            string worldFolder = Path.Combine(savesFolder, worldName);
            string backupFolder = Path.Combine(root, "backups", worldName + "_1");

            try
            {
                Directory.CreateDirectory(worldFolder);
                Directory.CreateDirectory(backupFolder);
                string levelPath = Path.Combine(worldFolder, "level.dat");
                await File.WriteAllTextAsync(levelPath, "current world");

                string backupPath = Path.Combine(backupFolder, "backup.zip");
                using (var archive = ZipFile.Open(backupPath, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("level.dat").Open()))
                {
                    writer.Write("backup world");
                }

                await Assert.ThrowsAsync<IOException>(() =>
                    WorldBackupService.RestoreWorldBackupAsync(backupPath, savesFolder));

                Assert.True(File.Exists(levelPath));
                Assert.Equal("current world", await File.ReadAllTextAsync(levelPath));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
