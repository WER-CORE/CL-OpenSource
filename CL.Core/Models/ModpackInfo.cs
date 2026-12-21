using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Models
{
    public class ModpackInfo
    {
        public string Name { get; set; } = string.Empty;
        public string TypeSite { get; set; } = string.Empty;
        public string MinecraftVersion { get; set; } = string.Empty;
        public string LoaderVersion { get; set; } = string.Empty;
        public string LoaderType { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string PathJson { get; set; } = string.Empty;
        public string UrlImage { get; set; } = string.Empty;
        public bool IsConsoleLogOpened { get; set; } = false;
        public int OPack { get; set; } = 4096;
        public int Wdith { get; set; } = 800;
        public int Height { get; set; } = 600;
        public bool EnterInServer { get; set; } = false;
        public string ServerIP { get; set; } = "Назва сервера";
        public string JavaPath { get; set; } = string.Empty;
        public string? AccentColor { get; set; }
        public string? BadgeText { get; set; }
        public string? BannerPath { get; set; }
        public string? Description { get; set; }
    }
}
