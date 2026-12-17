using MassiveArmy.Networking;

namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetDevelopment
    {
        internal bool SettlementBuildingVisible(ulong id)
        {
            if (NetworkPresentation) return SurvivalNetworkSession.Active?.SettlementClaimed(id) != true;
            return IndustrialAuthority == null || !BuildStorage.HasSettlementClaim(id);
        }

        internal (object Owner,int Count) SettlementClaims()
        {
            if(NetworkPresentation)
            {
                var session=SurvivalNetworkSession.Active;
                return (session,session?.SettlementClaimCount??0);
            }
            var storage=IndustrialAuthority==null?null:BuildStorage;
            return (storage,storage?.settlementClaims?.Count??0);
        }

        internal bool TrySettlementPlot(Double3 point,out SettlementPlot plot)
        {
            plot = default;
            return localSettlementView != null && localSettlementView.TryGetNearbyPlot(point,out plot);
        }

        bool ClaimNearbySettlement()
        {
            if (!IsSurvival || NetworkPresentation || IndustrialAuthority == null ||
                PersonalInventory.Equipped != "building-blueprint" ||
                !TrySettlementPlot(RenderToBody(view.transform.position),out var plot)) return false;
            var problem = SurvivalSettlementConstruction.Claim(IndustrialAuthority,1,definition.bodyId,BuildStorage,
                plot,SettlementClaimProfiles,out var next);
            if (problem != null) { SurvivalNotice = problem; return true; }
            playerConstruction?.Dispose();
            playerConstruction=null;
            survivalBuildStorage = playerBuildLandState = next;
            playerConstruction = new PlayerBuildingWorld(this,surface);
            localSettlementView.Invalidate();
            SurvivalNotice = "Building claimed. Its modules can now be edited with the construction blueprint.";
            return true;
        }

        PlayerModuleProfile[] claimProfiles;
        PlayerModuleProfile[] SettlementClaimProfiles => claimProfiles ??= PlayerBuildingProfiles.Create(true);
    }
}
