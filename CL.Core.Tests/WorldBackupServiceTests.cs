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
            string root = Directory.CreateTempSubdirectory("cl-world-restore-").FullName;
            const string worldName = "test-world";
            var restoreTime = new DateTime(2026, 1, 1);
            string savesFolder = Path.Combine(root, "saves");
            string worldFolder = Path.Combine(savesFolder, worldName);
            string backupFolder = Path.Combine(root, "backups", worldName + "_1");
            string occupiedFolder = Path.Combine(savesFolder, $"{worldName}_OLD_{restoreTime.Ticks}");

            try
            {
                Directory.CreateDirectory(worldFolder);
                Directory.CreateDirectory(backupFolder);
                string levelPath = Path.Combine(worldFolder, "level.dat");
                await File.WriteAllTextAsync(levelPath, "current world");
                Directory.CreateDirectory(occupiedFolder);
                string occupiedFile = Path.Combine(occupiedFolder, "level.dat");
                await File.WriteAllTextAsync(occupiedFile, "another world");

                string backupPath = Path.Combine(backupFolder, "backup.zip");
                using (var archive = ZipFile.Open(backupPath, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("level.dat").Open()))
                {
                    writer.Write("backup world");
                }

                var error = await Assert.ThrowsAsync<IOException>(() =>
                    WorldBackupService.RestoreWorldBackupAsync(backupPath, savesFolder, restoreTime));

                Assert.IsAssignableFrom<IOException>(error.InnerException);
                Assert.Equal("current world", await File.ReadAllTextAsync(levelPath));
                Assert.Equal("another world", await File.ReadAllTextAsync(occupiedFile));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
