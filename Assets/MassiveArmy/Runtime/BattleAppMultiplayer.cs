using System;
using MassiveArmy.Networking;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UIElements;

namespace MassiveArmy {
    public sealed partial class BattleApp {
        VisualElement multiplayerPage;Label multiplayerStatus;ScrollView serverRows;TextField relayInput;int serverQueryGeneration;
        Planetary.PlanetDevelopment preparedNetworkPlanet;
        Coroutine networkPlanetPreparation;
        void ShowMultiplayer(){
            if(multiplayerPage!=null){multiplayerPage.RemoveFromHierarchy();multiplayerPage=null;}
            multiplayerPage=new VisualElement();multiplayerPage.style.position=Position.Absolute;multiplayerPage.style.left=40;multiplayerPage.style.top=40;multiplayerPage.style.right=40;multiplayerPage.style.bottom=40;multiplayerPage.style.backgroundColor=new Color(.025f,.04f,.065f,.99f);multiplayerPage.style.paddingLeft=24;multiplayerPage.style.paddingTop=24;menuUi.Add(multiplayerPage);
            L(multiplayerPage,"MULTIPLAYER SERVERS","heading");multiplayerStatus=L(multiplayerPage,"Signing in…","body");
            var controls=Box(multiplayerPage,"row");B(controls,"REFRESH",()=>RefreshServers(),null);relayInput=new TextField("Relay join code"){maxLength=16};relayInput.style.width=360;relayInput.style.minWidth=300;controls.Add(relayInput);B(controls,"JOIN CODE",()=>JoinSurvival(relayInput.value,null),null);
            B(controls,"BACK",()=>{++serverQueryGeneration;multiplayerPage?.RemoveFromHierarchy();multiplayerPage=null;_ = SurvivalNetworkSession.Active?.Disconnect(false);},null);
            serverRows=new ScrollView();multiplayerPage.Add(serverRows);RefreshServers();
        }
        async void RefreshServers(){
            int generation=++serverQueryGeneration;try{
                var discovery=new SurvivalServices();await discovery.Initialize("production","survival-client");var lobbies=await discovery.Query();
                if(generation!=serverQueryGeneration||multiplayerPage==null)return;serverRows.Clear();multiplayerStatus.text=lobbies.Count==0?"No registered servers found.":"Select a server to join.";
                foreach(var lobby in lobbies){var selected=lobby;string Read(string key)=>lobby.Data!=null&&lobby.Data.TryGetValue(key,out var value)?value.Value:"?";
                    var row=Box(serverRows,"row");L(row,lobby.Name+" · "+Read("players")+"/"+Read("capacity")+" · "+Read("region")+" · "+Read("relay"),"body");bool full=int.TryParse(Read("players"),out int players)&&int.TryParse(Read("capacity"),out int capacity)&&players>=capacity;var join=B(row,full?"FULL":"JOIN",()=>JoinSurvival("",selected.Id),null);join.SetEnabled(!full);
                }
            }catch(Exception e){if(generation==serverQueryGeneration&&multiplayerStatus!=null)multiplayerStatus.text="Server list unavailable: "+e.Message;}
        }
        async void JoinSurvival(string code,string lobby){
            if(string.IsNullOrWhiteSpace(code)&&lobby==null)return;multiplayerStatus.text="Connecting…";var session=SurvivalNetworkSession.Ensure();await session.Connect(this,code,lobby);if(multiplayerStatus!=null)multiplayerStatus.text=session.Status;
        }
        internal void StartNetworkSurvival(string definitionJson,SurvivalNetworkSession session){
            StartSurvivalGame();planetSession.NetworkPresentation=true;
            if(planetSession.definition!=null)ArmyLifetime.Destroy(planetSession.definition);
            var template=ScriptableObject.CreateInstance<Planetary.PlanetDefinition>();template.OverwriteSavedDefinition(definitionJson);planetSession.ConfigureDefinition(template,template.terrainSeed);ArmyLifetime.Destroy(template);
            planetSession.configuredRadius=planetSession.definition.radius;planetSession.terrainSeed=planetSession.definition.terrainSeed;planetSession.returnToMenu=()=>{_ = session.Disconnect();};session.BindWorld(planetSession);
        }

        internal void PrepareNetworkPlanet(Planetary.PlanetDefinition definition,float scale,SurvivalNetworkSession session){
            var prepared=preparedNetworkPlanet!=null?preparedNetworkPlanet.definition:null;
            if(prepared!=null&&prepared.bodyId==definition.bodyId&&prepared.terrainSeed==definition.terrainSeed
                &&prepared.radius==definition.radius&&prepared.terrainHeight==definition.terrainHeight&&prepared.oceanHeight==definition.oceanHeight)return;
            CancelNetworkPlanetPreparation();
            var host=new GameObject("Preparing "+definition.displayName);host.transform.SetParent(transform,false);
            var world=host.AddComponent<Planetary.PlanetDevelopment>();
            world.NetworkPresentation=world.DeferredInitialization=world.streamedTerrain=true;world.ResidentActive=false;
            world.ConfigureDefinition(definition);world.configuredRadius=definition.radius;world.terrainSeed=definition.terrainSeed;world.systemSizeMultiplier=scale;
            world.returnToMenu=()=>{_ = session.Disconnect();};
            preparedNetworkPlanet=world;
            networkPlanetPreparation=StartCoroutine(PrepareNetworkPlanetFrames(world));
        }
        internal bool HasPreparedNetworkPlanet=>preparedNetworkPlanet!=null;
        /// <summary>Body loaded and waiting to be entered, or 0.</summary>
        internal int ReadyNetworkPlanet=>preparedNetworkPlanet!=null&&preparedNetworkPlanet.Ready?preparedNetworkPlanet.definition.bodyId:0;
        System.Collections.IEnumerator PrepareNetworkPlanetFrames(Planetary.PlanetDevelopment world){
            var steps=world.InitializeOverFrames();
            while(true){
                bool more;
                try{more=steps.MoveNext();}
                catch(Exception error){Debug.LogException(error);preparedNetworkPlanet=null;networkPlanetPreparation=null;ArmyLifetime.Destroy(world.gameObject);yield break;}
                if(!more)break;
                yield return steps.Current;
            }
            networkPlanetPreparation=null;
        }
        internal bool ActivatePreparedNetworkPlanet(int body,SurvivalNetworkSession session){
            if(preparedNetworkPlanet==null||!preparedNetworkPlanet.Ready||preparedNetworkPlanet.definition.bodyId!=body)return false;
            var old=planetSession;
            planetSession=preparedNetworkPlanet;preparedNetworkPlanet=null;
            if(old!=null)old.SetResidentActive(false);
            session.BindWorld(planetSession);planetSession.SetResidentActive(true);
            if(old!=null)ArmyLifetime.Destroy(old.gameObject);
            return true;
        }
        internal void CancelNetworkPlanetPreparation(){
            if(networkPlanetPreparation!=null)StopCoroutine(networkPlanetPreparation);
            networkPlanetPreparation=null;
            if(preparedNetworkPlanet!=null)ArmyLifetime.Destroy(preparedNetworkPlanet.gameObject);
            preparedNetworkPlanet=null;
        }
        internal void ReturnFromNetwork(){ReturnMenu();View.enabled=true;ShowMultiplayer();}
    }
}
