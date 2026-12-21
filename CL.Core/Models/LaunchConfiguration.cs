using CmlLib.Core.Auth;

namespace CL.Core.Models
{
    public class LaunchConfiguration
    {
        public bool IsOffline { get; set; }
        public int MinimumRamMb { get; set; }
        public int MaximumRamMb { get; set; }
        public int ScreenWidth { get; set; }
        public int ScreenHeight { get; set; }
        public MSession Session { get; set; } = new();
        public AccountType AccountType { get; set; }
        public bool IsFullscreen { get; set; }
        public string ServerIp { get; set; } = string.Empty;
        public string ServerName { get; set; } = string.Empty;
        public int ServerPort { get; set; }
        public bool JoinServer { get; set; }
        public bool AllowOfflineLan { get; set; } = true;
        public string? JavaPath { get; set; }
    }
}
