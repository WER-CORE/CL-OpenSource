using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Services
{
    public class ModInfo
    {
        public int Index { get; set; }
        public string ImageURL { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string ProjectId { get; set; } = string.Empty;
        public string FileId { get; set; } = string.Empty;
        public string Loader { get; set; } = string.Empty;
        public string LoaderType { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
    }
    public class ModFile
    {
        [JsonProperty("url")]
        public string Url { get; set; } = string.Empty;

        [JsonProperty("filename")]
        public string Filename { get; set; } = string.Empty;

        [JsonProperty("primary")]
        public bool Primary { get; set; }
    }
}
