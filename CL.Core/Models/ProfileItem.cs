namespace CL.Core.Models
{
    public class ProfileItem
    {
        public string NameAccount { get; set; } = string.Empty;
        public string UUID { get; set; } = string.Empty;
        public string AccessToken { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = string.Empty;
        public int Index { get; set; }
        public AccountType TypeAccount { get; set; }
        public string LicenseType { get; set; } = "None";
        public string LastAuthTime { get; set; } = string.Empty;
    }
}
