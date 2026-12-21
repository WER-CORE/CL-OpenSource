using CL.Core.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Models
{
    public class CustomModpackManifest
    {
        public string Name { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Minecraft { get; set; } = string.Empty;
        public string Loader { get; set; } = string.Empty;
        public string LoaderVersion { get; set; } = string.Empty;
        public bool HasCustomIcon { get; set; }
        public string? AccentColor { get; set; }
        public string? BadgeText { get; set; }
        public string? BannerPath { get; set; }
        public string? Description { get; set; }
        public List<ModInfo> Files { get; set; } = new List<ModInfo>();
    }
}
