using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Models
{
    public class LanguageItem
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string FlagUrl { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public int Progress { get; set; }
    }
}
