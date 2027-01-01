namespace MassiveArmy.Industrial {
    /// <summary>Where a survivor has come from: one letter for every black hole they passed through. Everyone shares one galaxy
    /// whatever it says. It is an address on the map of a spinning black hole, which repeats for ever upwards.</summary>
    public static class Worldline {
        public const char Universe='U',Parallel='P',Antiverse='A',ParallelAntiverse='X';
        /// <summary>Within this many degrees of the axis the way leads through the middle of the ring, not past it.</summary>
        public const double RingMiddle=7;
        public const int Longest=999;
        public static int Crossings(string line)=>line?.Length??0;
        public static char Region(string line)=>string.IsNullOrEmpty(line)?Universe:line[line.Length-1];
        /// <summary>Through the middle of the ring is an antiverse, past it another universe. Going in over the south pole comes out on the parallel side.</summary>
        public static char Leads(double offAxis,bool north)=>offAxis<=RingMiddle?north?Antiverse:ParallelAntiverse:north?Universe:Parallel;
        public static string Cross(string line,double offAxis,bool north){
            line??="";char next=Leads(offAxis,north);return line.Length>=Longest?line.Substring(0,Longest-1)+next:line+next;
        }
        static string Short(char region)=>region==Parallel?"P":region==Antiverse?"A":region==ParallelAntiverse?"PA":"U";
        public static string Name(char region)=>region==Parallel?"PARALLEL UNIVERSE":region==Antiverse?"ANTIVERSE":region==ParallelAntiverse?"PARALLEL ANTIVERSE":"UNIVERSE";
        public static string Code(char region,int level)=>Short(region)+"-"+level;
        public static string Code(string line)=>Code(Region(line),Crossings(line));
        public static string Title(string line)=>Name(Region(line))+" "+Crossings(line);
    }
}
