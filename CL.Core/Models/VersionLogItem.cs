using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CL.Core.Models
{
    public class VersionLogItem
    {
        public string VersionId { get; set; } = string.Empty;
        public string IconPath { get; set; } = string.Empty;
        public string VersionType { get; set; } = string.Empty;
        public override string ToString()
        {
            return VersionId;
        }
    }

}
