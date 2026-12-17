using System.Collections.Generic;

namespace MassiveArmy.Planetary
{
    internal sealed class SurvivalRoadReservation
    {
        readonly SurvivalRoadIndex index;
        readonly SurvivalSettlementAtlas atlas;
        readonly SurvivalSettlementSettings settings;
        readonly List<int> nearby=new List<int>();
        readonly Dictionary<int,SurvivalSettlementLayout> streetLayouts=new Dictionary<int,SurvivalSettlementLayout>();
        readonly float maxSiteRadius;

        internal SurvivalRoadReservation(SurvivalRoadIndex index,SurvivalSettlementAtlas atlas,SurvivalSettlementSettings settings)
        {
            this.index=index;
            this.atlas=atlas;
            this.settings=settings;
            foreach(var site in atlas.Sites)maxSiteRadius=System.Math.Max(maxSiteRadius,site.Radius);
        }

        // Worker-safe. Building slots and distant roof groups use the same route reserve.
        internal bool RegionalCovers(Double3 point,float margin)
        {
            double length=point.Magnitude;
            return length>1&&index.Covers(point*(1/length),margin,settings.roads);
        }

        // Main-thread spawn and persisted-node queries also consider district streets.
        internal bool WithinSettlement(Double3 point)
        {
            var direction=PlanetPrecisionPolicy.Direction(point);
            atlas.Nearby(direction,maxSiteRadius,nearby);
            foreach(int id in nearby)
            {
                var site=atlas.Sites[id];
                if(CubeSphere.ArcDistance(direction,site.Direction,index.Terrain.Radius)<=site.Radius)return true;
            }
            return false;
        }

        internal bool Covers(Double3 point,float margin)
        {
            if(RegionalCovers(point,margin))return true;
            var direction=PlanetPrecisionPolicy.Direction(point);
            float fringe=settings.buildingCatalogueVersion>=4?8*settings.demographics.blockSpacingMetres:settings.demographics.blockSpacingMetres;
            atlas.Nearby(direction,maxSiteRadius+margin+fringe,nearby);
            foreach(int id in nearby)
            {
                var layout=Layout(id);
                if(layout.StreetCovers(direction,margin+.75f)||layout.FieldCovers(direction,margin))return true;
            }
            return false;
        }

        SurvivalSettlementLayout Layout(int id)
        {
            if(!streetLayouts.TryGetValue(id,out var layout))
                streetLayouts.Add(id,layout=new SurvivalSettlementLayout(index.Terrain,settings,atlas.Sites[id],this));
            return layout;
        }

        internal bool AllowsGroundCover(Double3 point)
        {
            if(Covers(point,.85f))return false;
            var direction=PlanetPrecisionPolicy.Direction(point);
            atlas.Nearby(direction,maxSiteRadius+settings.demographics.blockSpacingMetres,nearby);
            foreach(int id in nearby)
            {
                var site=atlas.Sites[id];
                if(CubeSphere.ArcDistance(direction,site.Direction,index.Terrain.Radius)<=site.Radius+settings.demographics.blockSpacingMetres&&
                    !Layout(id).AllowsGroundCover(point,direction))return false;
            }
            return true;
        }
    }
}
