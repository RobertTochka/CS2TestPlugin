using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CS2TestPlugin
{
    public class LeaveStats
    {
        public int TimeOfLeave { get;set; }
        public DateTime TimeOfLastLeave { get; set; } = DateTime.MinValue;
        public bool IsLateEnter { get;set; }
    }
}
