using CL.Core.Services;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Models
{
    public class ModVersion
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("version_number")]
        public string VersionNumber { get; set; } = string.Empty;

        [JsonProperty("game_versions")]
        public List<string> GameVersions { get; set; } = new();

        [JsonProperty("loaders")]
        public List<string> Loaders { get; set; } = new();

        [JsonProperty("files")]
        public List<ModFile> Files { get; set; } = new();
    }

}
