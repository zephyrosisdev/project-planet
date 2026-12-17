using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    [Serializable]
    public sealed class SurvivalSettlementClaim
    {
        public long site;
        public ulong building;
        public Double3 anchor;
    }

    // A claim and its first editable copy go through the same existing construction
    // journal entry. Removing the last player module leaves the claim as a tombstone.
    internal static class SurvivalSettlementConstruction
    {
        internal static string Claim(IndustrialAuthority authority, long actorId, int body, PlayerBuildStorage source,
            SettlementPlot plot, PlayerModuleProfile[] profiles, out PlayerBuildStorage committed)
        {
            committed = null;
            var actor = authority.World.Actor(actorId);
            if (actor == null || actor.health <= 0 || actor.pose.frame != 0 || actor.pose.body != body)
                return "Construction requires a living player on the surface";
            string policy = authority.World.ConstructionPolicyError(actorId);
            if (policy != null) return policy;
            if (!plot.Available(id=>!source.HasSettlementClaim(id)))
                return "This plot has already been claimed";
            if(plot.TowerFloors>0)return "This city tower is unavailable for construction claims";
            var modules = SurvivalSettlementBlueprint.Build(plot,profiles);
            if (modules.Length == 0) return "No building on this plot";
            var position = new Double3(actor.pose.x,actor.pose.y,actor.pose.z);
            var local = Double3.Rotate(Quaternion.Inverse(plot.Rotation),position-plot.Anchor).Float;
            bool close = false;
            foreach (var module in modules)
            {
                Vector3 p = Quaternion.Euler(0,-module.yaw,0)*(local-module.position);
                if (profiles[(int)module.kind].interactionBounds.SqrDistance(p) <= PlayerBuildingProfiles.Reach*PlayerBuildingProfiles.Reach)
                { close = true; break; }
            }
            if (!close) return "Move within construction reach";
            var placement = new PlayerBuildAuthority(authority,_ => null);
            foreach (var module in modules)
            {
                var profile = profiles[(int)module.kind];
                var positionAt = plot.Anchor+Double3.Rotate(plot.Rotation,new Double3(module.position));
                var rotationAt = plot.Rotation*Quaternion.Euler(0,module.yaw,0);
                if (placement.Overlaps(body,positionAt,rotationAt,profile.Shape(module.open),profile.bounds.center.magnitude+profile.bounds.extents.magnitude))
                    return "Existing construction occupies this plot";
            }
            int count = modules.Length;
            foreach (var existing in source.playerBuildSites) count += existing.modules.Count;
            if (count > 4096 || source.playerBuildSites.Count >= 128) return "Region construction limit reached";

            var next = JsonUtility.FromJson<PlayerBuildStorage>(JsonUtility.ToJson(source));
            var site = new PlayerBuildSite { id = authority.World.AllocateId(), owner = actorId, anchor = plot.Anchor, rotation = plot.Rotation };
            var ids = new Dictionary<long,long>(modules.Length);
            foreach (var module in modules)
            {
                long generated = module.id;
                module.id = authority.World.AllocateId();
                ids.Add(generated,module.id);
                if (module.parent != 0) module.parent = ids[module.parent];
                // The baseline structure has no paid player receipt.
                module.resourceConstruction = true;
                module.constructionPaid = new List<ItemStack>();
                site.modules.Add(module);
            }
            next.playerBuildSites.Add(site);
            next.settlementClaims ??= new List<SurvivalSettlementClaim>();
            next.settlementClaims.Add(new SurvivalSettlementClaim { building = plot.BuildingId, site = site.id, anchor = plot.Anchor });
            PlayerBuildProjection.Commit(authority,actorId,body,next,new List<ItemStack>(),false);
            committed = next;
            return null;
        }
    }
}
