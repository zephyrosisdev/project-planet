using System;

namespace MassiveArmy.Planetary
{
    internal static class SettlementFootprints
    {
        internal static int Minimum(SettlementFootprint shape) => shape switch
        {
            SettlementFootprint.EnclosedCourt or SettlementFootprint.Sawtooth => 6,
            SettlementFootprint.TShape or SettlementFootprint.Cross or SettlementFootprint.HShape or SettlementFootprint.SideCourts => 5,
            _ => 3
        };

        internal static bool Contains(SettlementFootprint shape,int width,int depth,int x,int z)
        {
            int wing=Math.Max(1,width/3), end=width-wing, band=Math.Max(1,depth/3);
            bool centreX=x>=wing&&x<end, centreZ=z>=band&&z<depth-band;
            return shape switch
            {
                SettlementFootprint.MirroredL => z>=depth/2||x>=width/2,
                SettlementFootprint.TShape => centreX||z>=depth-band,
                SettlementFootprint.Cross => centreX||centreZ,
                SettlementFootprint.HShape => !centreX||centreZ,
                SettlementFootprint.Stepped => x>=Math.Max(0,2-z*3/depth)&&x<width-Math.Max(0,z*3/depth-1),
                SettlementFootprint.EnclosedCourt => !centreX||!centreZ,
                SettlementFootprint.RearWing => z<band||centreX||z>=depth-band&&x<end,
                SettlementFootprint.SideCourts => centreX||!centreZ,
                SettlementFootprint.NarrowFront => z<depth/2||x>=width/3&&x<width-width/3,
                SettlementFootprint.Sawtooth => z>=band||x%3!=1,
                _ => true
            };
        }
    }
}
