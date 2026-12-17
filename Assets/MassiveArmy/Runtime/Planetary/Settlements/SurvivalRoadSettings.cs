using System;
using System.IO;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    [Serializable]
    public struct SurvivalRoadProfile
    {
        [Range(0,8)] public int forwardLanes,reverseLanes;
        [Range(2f,6f)] public float laneWidth;
        [Range(0f,8f)] public float shoulderWidth,medianWidth;
        [Range(0f,5f)] public float pavementWidth;
        public bool laneMarkings;
        public float RoadWidth=>(forwardLanes+reverseLanes)*laneWidth+medianWidth;
        internal SurvivalRoadProfile(int lanes,float width,float shoulder,float median,bool markings)
        {
            forwardLanes=lanes;reverseLanes=lanes;laneWidth=width;shoulderWidth=shoulder;
            medianWidth=median;pavementWidth=0;laneMarkings=markings;
        }
        internal void Validate()
        {
            if(forwardLanes<0||forwardLanes>8||reverseLanes<0||reverseLanes>8||forwardLanes+reverseLanes<1||
                !(laneWidth>=2&&laneWidth<=6)||!(shoulderWidth>=0&&shoulderWidth<=8)||
                !(medianWidth>=0&&medianWidth<=8)||!(pavementWidth>=0&&pavementWidth<=5))
                throw new InvalidDataException("Invalid survival road lane profile");
            if(medianWidth>0&&(forwardLanes==0||reverseLanes==0))throw new InvalidDataException("A divided road needs lanes in both directions");
        }
        // Lane centres and widths refer to the route direction A -> B.
        internal float LaneCentre(bool forward,int index)
        {
            int count=forward?forwardLanes:reverseLanes;
            if(index<0||index>=count)throw new ArgumentOutOfRangeException(nameof(index));
            float left=-RoadWidth*.5f;
            return left+(forward?reverseLanes*laneWidth+medianWidth:0)+(index+.5f)*laneWidth;
        }
    }

    [Serializable]
    public sealed class SurvivalRoadSettings
    {
        public SurvivalRoadProfile rural=new SurvivalRoadProfile(1,2.8f,.5f,0,false);
        public SurvivalRoadProfile regional=new SurvivalRoadProfile(1,3.3f,1,0,true);
        public SurvivalRoadProfile arterial=new SurvivalRoadProfile(2,3.5f,1,.8f,true);
        public SurvivalRoadProfile motorway=new SurvivalRoadProfile(3,3.6f,2.4f,1.8f,true);
        [Range(80,4000)] public float viewDistance=900;
        [Range(20,600)] public float markingDistance=240;
        [Range(4,96)] public int visibleTileLimit=48;
        public SurvivalRoadSettings Copy()=>(SurvivalRoadSettings)MemberwiseClone();
        internal void Validate()
        {
            rural.Validate();regional.Validate();arterial.Validate();motorway.Validate();
            if(!(viewDistance>=80&&viewDistance<=4000)||!(markingDistance>=20&&markingDistance<=600)||
                visibleTileLimit<4||visibleTileLimit>96)throw new InvalidDataException("Invalid survival road visibility settings");
        }
        internal SurvivalRoadProfile Profile(SurvivalRouteClass road)
        {
            switch(road){
                case SurvivalRouteClass.Railway:return new SurvivalRoadProfile(1,2.4f,.6f,0,false);
                case SurvivalRouteClass.FreightYard:return new SurvivalRoadProfile(1,2.4f,5.6f,0,false);
                case SurvivalRouteClass.Motorway:return motorway;
                case SurvivalRouteClass.Arterial:return arterial;
                case SurvivalRouteClass.Regional:return regional;
                default:return rural;
            }
        }
    }
}
