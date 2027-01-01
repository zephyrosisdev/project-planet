using System;
using System.Globalization;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    /// <summary>World-space instruments on the bridge: one mesh, rewritten only when a reading changes.
    /// Panel poses match the bezels in build_interior.py.</summary>
    public sealed partial class PlanetSpacecraft {
        readonly struct Panel {
            internal readonly Vector3 centre,right,up;internal readonly float width,height,text;
            internal Panel(Vector3 centre,Vector3 right,Vector3 up,float width,float height,float text){this.centre=centre;this.right=right;this.up=up;this.width=width;this.height=height;this.text=text;}
        }
        static readonly Vector3 ConsoleUp=new Vector3(0,.87f,.49f);
        static readonly Panel[] ScreenPanels={
            new Panel(new Vector3(0,-1.12f,3.24f),Vector3.right,ConsoleUp,1.15f,.36f,.078f),
            new Panel(new Vector3(-1.32f,-1.12f,3.24f),Vector3.right,ConsoleUp,1.15f,.36f,.078f),
            new Panel(new Vector3(1.32f,-1.12f,3.24f),Vector3.right,ConsoleUp,1.15f,.36f,.078f),
            new Panel(new Vector3(8.75f,-2.55f,.8f),Vector3.back,new Vector3(.5f,.866f,0),2.4f,.7f,.07f),
            new Panel(new Vector3(-8.75f,-2.55f,.8f),Vector3.forward,new Vector3(-.5f,.866f,0),2.4f,.7f,.07f)};
        static readonly Color ScreenGreen=new Color(1,.80f,.42f),ScreenAmber=new Color(1,.52f,.07f),ScreenRed=new Color(1,.12f,.05f),ScreenDim=new Color(.16f,.07f,.01f),
            ScreenGlass=new Color(.035f,.016f,.003f),ScreenScan=new Color(.07f,.032f,.006f),ScreenRule=new Color(.55f,.25f,.03f);
        Panel[] screenPanels;
        readonly ModularGeometry screenGeometry=new ModularGeometry();Material screenMaterial;Mesh screenMesh;string screenReadings;float nextScreenRefresh;ModularGeometry screenGeometryTarget;

        Renderer BuildShipScreens(GameObject root){
            screenReadings=null;fastReadings=null;fastScreens=null;screenGeometryTarget=screenGeometry;
            var cockpit=PilotModule;var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipScreen");
            if(cockpit==null||shader==null)return null;
            if(screenMaterial==null)screenMaterial=new Material(shader){name="Ship instruments"};screenMaterial.SetTexture("_Lettering",ShipLettering.Atlas);
            if(screenMesh==null){screenMesh=new Mesh{name="Ship instrument readings"};screenMesh.MarkDynamic();}
            var child=new GameObject("Bridge instruments");child.transform.SetParent(root.transform,false);
            screenPanels=assembly.Grid?GridScreenPanels:ScreenPanels;
            child.transform.localPosition=Local(cockpit.pose);child.transform.localRotation=Quaternion.Euler(0,cockpit.pose.yaw,0);
            child.AddComponent<MeshFilter>().sharedMesh=screenMesh;
            var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=screenMaterial;renderer.shadowCastingMode=ShadowCastingMode.Off;
            if(assembly.Grid){
                if(fastMesh==null){fastMesh=new Mesh{name="Ship flight readings"};fastMesh.MarkDynamic();}
                var live=new GameObject("Flight readings");live.transform.SetParent(child.transform,false);live.AddComponent<MeshFilter>().sharedMesh=fastMesh;
                fastScreens=live.AddComponent<MeshRenderer>();fastScreens.sharedMaterial=screenMaterial;fastScreens.shadowCastingMode=ShadowCastingMode.Off;
            }
            RefreshShipScreens();return renderer;
        }
        void PresentScreens(){if(screenMesh==null)return;if(active&&assembly!=null&&assembly.Grid)RefreshFastDeck();if(Time.unscaledTime<nextScreenRefresh)return;nextScreenRefresh=Time.unscaledTime+(active?.1f:.5f);RefreshShipScreens();}

        static string Number(double value,string format="0")=>value.ToString(format,CultureInfo.InvariantCulture);
        static string Metres(double metres)=>Math.Abs(metres)<10000?Number(metres)+" M":Number(metres/1000,"0.0")+" KM";
        void RefreshShipScreens(){
            if(screenMesh==null||assembly==null)return;
            if(assembly.Grid){RefreshFlightDeck();return;}
            double altitude=0,vertical=0;var velocity=pose.linearVelocity;double radius=pose.position.Magnitude;
            if(world!=null&&surface!=null&&radius>1){
                var up=pose.position.Float.normalized;
                altitude=Math.Max(0,radius-SimulationDefinition.radius-Math.Max(surface.SampleHeight(up),SimulationDefinition.oceanHeight)-8);
                vertical=Vector3.Dot(velocity.Float,up);
            }
            double generation=0,load=0;int rooms=0,offline=0;
            if(assembly.Grid){var deck=assembly.Deck;generation=deck.power.supply;load=deck.power.used;offline=deck.power.unwired.Count+deck.power.starved.Count;rooms=deck.rooms.Count-(deck.hasNavigationTable?1:0);}
            else foreach(var module in assembly.modules){var spec=ShipModules.Definitions[module.definition];generation+=spec.generation;if(module.powered)load+=spec.power;else if(spec.power>0)offline++;if(spec.room)rooms++;}
            float demand=Throttle;
            // The first build runs before the hatches are fitted.
            bool rear=hatches.Count>0&&hatches[0].fraction>.01f,inner=hatches.Count>1&&hatches[1].fraction>.01f;
            var lines=new[]{
                "ALT "+Metres(altitude),"SPD "+Number(velocity.Magnitude)+" M/S","V/S "+(vertical>=.5?"+":"")+Number(vertical)+" M/S",
                "DRIVE "+Number(EnginePower*100)+"%","RCS "+Number(ThrusterPower*100)+"%","THROTTLE "+Number(demand*100)+"%",
                Docked?"DOCKED":Landed?"LANDED":"IN FLIGHT",GearDeployed?"GEAR DOWN":"GEAR UP",rear||inner?"HATCH OPEN":"HATCH SEALED",
                "POWER","OUTPUT "+Number(generation)+" KW","LOAD "+Number(load)+" KW","RESERVE "+Number(Math.Max(0,generation-load))+" KW",offline>0?offline+" UNPOWERED":"ALL POWERED",
                "SHIP STATUS","MASS "+Number(assembly.Mass/1000,"0.0")+" T","SECTIONS "+rooms,"REAR HATCH "+(rear?"OPEN":"SHUT"),assembly.Grid?"PARTS "+assembly.blueprint.parts.Count:"INNER LOCK "+(inner?"OPEN":"SHUT"),"CABIN "+(assembly.Grid?(rear&&inner||Open(2)&&Open(3)?"VENTED":"PRESSURE OK"):rear&&inner?"VENTED":"PRESSURE OK")};
            string readings=string.Join("|",lines);if(readings==screenReadings)return;screenReadings=readings;
            screenGeometry.Clear();
            // Every instrument is the same old tube: dark amber glass, a ruled border and scan lines.
            foreach(var panel in screenPanels){
                float w=panel.width+panel.text*.5f,h=panel.height+panel.text*.3f,line=panel.text*.09f;
                Plate(panel,-w/2,h/2,w,h,ScreenGlass,.004f);
                Plate(panel,-w/2,h/2,w,line,ScreenRule,.008f);Plate(panel,-w/2,-h/2+line,w,line,ScreenRule,.008f);
                Plate(panel,-w/2,h/2,line,h,ScreenRule,.008f);Plate(panel,w/2-line,h/2,line,h,ScreenRule,.008f);
                for(float y=h/2-line*3;y>-h/2+line*3;y-=line*3)Plate(panel,-w/2+line*2,y,w-line*4,line,ScreenScan,.006f);
            }
            for(int i=0;i<3;i++){
                Write(screenPanels[0],i,lines[i],ScreenGreen);
                Write(screenPanels[1],i,lines[3+i],ScreenGreen);
                Write(screenPanels[2],i,lines[6+i],i==2&&(rear||inner)?ScreenRed:ScreenAmber);
            }
            var power=screenPanels[3];
            for(int i=0;i<5;i++)Write(power,i,lines[9+i],i==0?ScreenAmber:i==4&&offline>0?ScreenRed:ScreenGreen);
            Gauge(power,5,generation>0?(float)(load/generation):1,load>generation*.9?ScreenRed:ScreenGreen);
            var status=screenPanels[4];
            for(int i=0;i<6;i++)Write(status,i,lines[14+i],i==0?ScreenAmber:ScreenGreen);
            screenGeometry.BuildInto(screenMesh);
        }
        // Text rows run down from the top of a panel.
        void Write(Panel panel,int row,string text,Color colour)=>Label(panel,-panel.width/2+panel.text*.4f,panel.height/2-panel.text*.85f-row*panel.text*1.45f,text,panel.text*.92f,colour,-1);
        void Gauge(Panel panel,int row,float fraction,Color colour){
            float y=panel.height/2-panel.text*.5f-row*panel.text*1.45f,width=panel.width-panel.text;const int cells=20;
            for(int i=0;i<cells;i++)Pixel(panel,-width/2+i*width/cells,y,width/cells*.75f,panel.text*.8f,i<Mathf.RoundToInt(Mathf.Clamp01(fraction)*cells)?colour:ScreenDim);
        }
        // x,y is the top left corner on the panel, lifted just off the bezel.
        void Pixel(Panel panel,float x,float y,float width,float height,Color colour)=>Plate(panel,x,y,width,height,colour,.012f);
        void Plate(Panel panel,float x,float y,float width,float height,Color colour,float lift){
            var origin=panel.centre+Vector3.Cross(panel.up,panel.right)*lift+panel.right*x+panel.up*y;
            screenGeometryTarget.Quad(origin,origin+panel.right*width,origin+panel.right*width-panel.up*height,origin-panel.up*height,colour);
        }
        void DisposeShipScreens(){ArmyLifetime.Destroy(screenMaterial);ArmyLifetime.Destroy(screenMesh);ArmyLifetime.Destroy(fastMesh);}

    }
}
