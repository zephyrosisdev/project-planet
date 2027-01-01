using System;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>Looking around from the pilot seat: held on left Alt, eased back to straight ahead on release.</summary>
    internal static class CockpitLook
    {
        static float yaw,pitch;
        internal static Quaternion Rotation=>Quaternion.Euler(pitch,yaw,0);
        internal static void Step(Vector2 degrees,bool held,float seconds)
        {
            if(held){yaw=Mathf.Clamp(yaw+degrees.x,-150,150);pitch=Mathf.Clamp(pitch-degrees.y,-70,75);return;}
            float ease=1-Mathf.Exp(-12*seconds);yaw=Mathf.Lerp(yaw,0,ease);pitch=Mathf.Lerp(pitch,0,ease);
        }
        internal static void Reset(){yaw=pitch=0;}
    }

    // The grid ship's flight deck displays, drawn into the same mesh as the other world-space screens.
    public sealed partial class PlanetSpacecraft
    {
        static readonly Color SkyTone=new Color(.035f,.13f,.24f),GroundTone=new Color(.24f,.095f,.012f),Ink=new Color(.9f,.93f,1),Housing=new Color(.012f,.012f,.012f);
        const int RadarCells=18;
        readonly float[] radarHeights=new float[RadarCells*RadarCells],radarSweep=new float[RadarCells*RadarCells];
        Vector3 radarUp,radarAhead;float radarRange;int radarCursor=-1;bool radarReady;

        struct FlightData
        {
            internal float pitch,bank,heading,speed,vertical,throttle;internal double asl,agl,latitude,longitude;internal Vector3 up,ahead;
        }

        FlightData ReadFlight()
        {
            var data=new FlightData{up=Vector3.up,ahead=Vector3.forward};
            double radius=pose.position.Magnitude;
            var velocity=pose.linearVelocity;data.speed=(float)velocity.Magnitude;
            data.throttle=Throttle;
            if(world==null||surface==null||radius<=1)return data;
            var up=pose.position.Float.normalized;data.up=up;
            data.vertical=Vector3.Dot(velocity.Float,up);
            data.asl=radius-SimulationDefinition.radius;
            data.agl=Math.Max(0,data.asl-Math.Max(surface.SampleHeight(up),SimulationDefinition.oceanHeight)-8);
            var north=Vector3.ProjectOnPlane(Vector3.up,up);if(north.sqrMagnitude<1e-5f)north=Vector3.ProjectOnPlane(Vector3.forward,up);north.Normalize();
            var forward=pose.rotation*Vector3.forward;var ahead=Vector3.ProjectOnPlane(forward,up);if(ahead.sqrMagnitude<1e-5f)ahead=north;ahead.Normalize();
            data.ahead=ahead;
            data.pitch=Mathf.Asin(Mathf.Clamp(Vector3.Dot(forward,up),-1,1))*Mathf.Rad2Deg;
            PlanetFlightInstrumentMath.Bank(pose.rotation,up,out data.bank);
            data.heading=Mathf.Repeat(Vector3.SignedAngle(north,ahead,up),360);
            data.latitude=Math.Asin(Mathf.Clamp(up.y,-1,1))*Mathf.Rad2Deg;data.longitude=Math.Atan2(up.x,up.z)*Mathf.Rad2Deg;
            return data;
        }

        // Attitude and air data get their own mesh, redrawn every frame for the pilot and eased between
        // simulation steps, so needles and the horizon glide while the other displays update slowly.
        readonly ModularGeometry fastGeometry=new ModularGeometry();Mesh fastMesh;Renderer fastScreens;string fastReadings;FlightData eased;bool easedReady;int easedPassages;float easedSettle;

        FlightData Ease(FlightData target)
        {
            float dt=Mathf.Min(.1f,Time.unscaledDeltaTime);
            // Through a wormhole the horizon is another planet's. It rolls over to it instead of snapping.
            if(easedReady&&easedPassages!=Passages){easedSettle=1.6f;eased.asl=target.asl;eased.agl=target.agl;}
            easedPassages=Passages;easedSettle=Mathf.Max(0,easedSettle-dt);
            if(!easedReady||easedSettle<=0&&Math.Abs(target.asl-eased.asl)>5000){easedReady=true;return eased=target;}
            float k=1-Mathf.Exp(-Mathf.Lerp(14,3,easedSettle/.8f)*dt);
            eased.pitch=Mathf.Lerp(eased.pitch,target.pitch,k);eased.bank=Mathf.LerpAngle(eased.bank,target.bank,k);eased.heading=Mathf.Repeat(Mathf.LerpAngle(eased.heading,target.heading,k),360);
            eased.speed=Mathf.Lerp(eased.speed,target.speed,k);eased.vertical=Mathf.Lerp(eased.vertical,target.vertical,k);
            if(easedSettle>0){eased.asl=target.asl;eased.agl=target.agl;}else {eased.asl+=(target.asl-eased.asl)*k;eased.agl+=(target.agl-eased.agl)*k;}eased.latitude=target.latitude;eased.longitude=target.longitude;eased.up=target.up;eased.ahead=target.ahead;
            return eased;
        }

        void RefreshFastDeck()
        {
            if(fastMesh==null||screenPanels==null)return;
            var flight=Ease(ReadFlight());
            string signature=string.Join("|",Mathf.RoundToInt(flight.pitch*10),Mathf.RoundToInt(flight.bank*10),Mathf.RoundToInt(flight.heading*4),Mathf.RoundToInt(flight.speed*10),Mathf.RoundToInt(flight.vertical*10),Math.Round(flight.agl,1),Math.Round(flight.asl),flight.latitude.ToString("0.00"),flight.longitude.ToString("0.00"));
            if(signature==fastReadings)return;fastReadings=signature;
            var slow=screenGeometryTarget;screenGeometryTarget=fastGeometry;fastGeometry.Clear();
            Frame(screenPanels[0]);Frame(screenPanels[1]);Attitude(screenPanels[0],flight);Dials(screenPanels[1],flight);
            fastGeometry.BuildInto(fastMesh);screenGeometryTarget=slow;
        }

        static string Plain(string text)=>(text??"").Replace('\u2192','-').ToUpperInvariant();
        float Lines(Panel p,float x,float y,string text,float size,Color colour,int columns)
        {
            foreach(var line in Plain(text).Split('\n'))
            {
                var rest=line.Trim();
                while(rest.Length>0&&y>-p.height/2+.045f){
                    int cut=rest.Length;float room=columns*size*6/7;
                    if(ShipLettering.Measure(rest,size*1.06f)>room){
                        cut=1;while(cut<rest.Length&&ShipLettering.Measure(rest.Substring(0,cut+1),size*1.06f)<=room)cut++;
                        int space=rest.LastIndexOf(' ',cut);if(space>0)cut=space;
                    }
                    Label(p,x,y,rest.Substring(0,cut).TrimEnd(),size,colour,-1);y-=size*1.55f;rest=rest.Substring(cut).TrimStart();
                }
            }
            return y;
        }
        // The same trajectory and approach drawings the old overlay used, redrawn on the panel.
        void Plot(Panel p,System.Collections.Generic.List<(Vector2 a,Vector2 b,Color colour)> lines,Vector2 from,Vector2 to,float scale)
        {
            foreach(var line in lines)
            {
                var a=to+new Vector2(line.a.x-from.x,from.y-line.a.y)*scale;var b=to+new Vector2(line.b.x-from.x,from.y-line.b.y)*scale;
                Stroke(p,a,b,.0022f,line.colour);
            }
        }
        void OrbitDisplay(Panel p)
        {
            float left=-p.width/2+.016f,top=p.height/2-.026f;
            Label(p,left,top,"ORBIT",.024f,ScreenAmber,-1);
            if(!active||mapDrawing==null){Label(p,0,0,"PILOT SEAT EMPTY",.024f,ScreenRule);return;}
            float map=Mathf.Min(p.height-.1f,p.width*.42f);Plot(p,mapDrawing.Lines,new Vector2(167,140),new Vector2(left+map/2,-.03f),map/270);
            float x=left+map+.014f;int columns=Mathf.FloorToInt((p.width/2-x)/(.018f*6/7));
            Lines(p,x,top-.042f,statusLabel?.text+"\n"+readoutLabel?.text,.018f,Ink,columns);
        }
        void ApproachDisplay(Panel p)
        {
            float left=-p.width/2+.016f,top=p.height/2-.026f;int columns=Mathf.FloorToInt((p.width-.032f)/(.02f*6/7));
            Label(p,left,top,"APPROACH AND SYSTEMS",.024f,ScreenAmber,-1);
            if(!active||landingLabel==null){Label(p,0,0,"PILOT SEAT EMPTY",.024f,ScreenRule);return;}
            float y=Lines(p,left,top-.042f,landingLabel.text,.02f,landingLabel.style.color.value.a>0?landingLabel.style.color.value:Ink,columns);
            y=Lines(p,left,y,landingInfo.text+"\n"+orbitalDockLabel.text+"\n"+weaponLabel.text,.02f,Ink,columns);
            if(landingDrawing.Lines.Count>0)Plot(p,landingDrawing.Lines,new Vector2(0,0),new Vector2(left,y-.004f),(p.width-.05f)/300);
            Label(p,left,-p.height/2+.022f,"ALT LOOK - T LIGHTS - G GEAR - B BRAKE",.0145f,ScreenRule,-1);
        }

        // A few terrain samples per refresh, so the scope never costs a frame.
        void SweepRadar(FlightData flight)
        {
            if(surface==null||world==null)return;
            double radius=SimulationDefinition.radius;
            float range=(float)Math.Min(radius*.6,Math.Max(1500,flight.agl*2.5));
            if(radarCursor<0)
            {
                bool moved=!radarReady||Vector3.Angle(flight.up,radarUp)*Mathf.Deg2Rad*radius>radarRange*.12f||Vector3.Angle(flight.ahead,radarAhead)>9||range>radarRange*1.35f||range<radarRange*.7f;
                if(!moved)return;
                radarUp=flight.up;radarAhead=flight.ahead;radarRange=range;radarCursor=0;
            }
            var right=Vector3.Cross(radarUp,radarAhead).normalized;
            for(int n=0;n<(radarReady?24:RadarCells*RadarCells)&&radarCursor<radarSweep.Length;n++,radarCursor++)
            {
                float x=((radarCursor%RadarCells+.5f)/RadarCells*2-1)*radarRange,y=((radarCursor/RadarCells+.5f)/RadarCells*2-1)*radarRange;
                var direction=(radarUp*(float)radius+right*x+radarAhead*y).normalized;
                radarSweep[radarCursor]=surface.SampleHeight(direction);
            }
            if(radarCursor>=radarSweep.Length){Array.Copy(radarSweep,radarHeights,radarSweep.Length);radarReady=true;radarCursor=-1;}
        }

        void RefreshFlightDeck()
        {
            var flight=ReadFlight();SweepRadar(flight);
            var deck=assembly.Deck;
            bool[] doors=new bool[4];for(int i=0;i<4;i++)doors[i]=hatches.Count>i&&hatches[i].fraction>.01f;
            string signature=string.Join("|",Mathf.RoundToInt(flight.pitch*2),Mathf.RoundToInt(flight.bank*2),Mathf.RoundToInt(flight.heading),Mathf.RoundToInt(flight.speed),Mathf.RoundToInt(flight.vertical),
                Math.Round(flight.agl),Math.Round(flight.asl),Mathf.RoundToInt(flight.throttle*50),Mathf.RoundToInt(EnginePower*100),Mathf.RoundToInt(ThrusterPower*100),
                Landed,Docked,GearDeployed,ExternalLights,doors[0],doors[1],doors[2],doors[3],FlightAssistEnabled,RotationLocked,AutoFlightActive,
                Math.Round(deck.power.supply),Math.Round(deck.power.used),deck.power.unwired.Count,deck.power.starved.Count,radarReady?radarCursor:-2,assembly.revision,Mathf.FloorToInt(WarpCharge*50),Warping,Mathf.FloorToInt(fold.charge*50),Mathf.CeilToInt(fold.cooldown),Mathf.FloorToInt(fold.strain*50),fold.open,Mathf.CeilToInt(held.left),Mathf.CeilToInt(fold.outage));
            ReadCompanions();signature+="|"+TravellerWorldline;foreach(var c in companions)signature+="|"+c.name+c.universe+c.aboard;
            if(screenReadings==null)fastReadings=null;
            signature+="|"+(active?Mathf.FloorToInt(Time.unscaledTime*5):-1);
            RefreshFastDeck();if(signature==screenReadings)return;screenReadings=signature;
            screenGeometry.Clear();
            var panels=screenPanels;
            // The crew stations' screens stand on consoles that a one-seat cockpit does not have.
            var seat=assembly.Cockpit.pose;bool crewed=deck.RoomAt(seat.x+3,seat.y,seat.z)?.part=="station";
            bool folds=crewed&&panels.Length>9&&FoldCore?.Fitted==true;
            for(int i=2;i<Mathf.Min(panels.Length,folds?10:9);i++)if(crewed||i!=5&&i!=6)Frame(panels[i]);
            if(NearHole(60,out var hole,out var fall))WellScope(panels[2],hole,fall);else Radar(panels[2],flight);
            Engines(panels[3],flight,deck);
            Annunciators(panels[4],doors,deck);
            if(crewed){PowerStation(panels[5],deck);DriveConsole(panels[6],deck);}if(folds)FoldConsole(panels[9]);
            if(crewed&&panels.Length>10){Frame(panels[10]);SpacetimeMap(panels[10]);}
            OrbitDisplay(panels[7]);
            ApproachDisplay(panels[8]);
            screenGeometry.BuildInto(screenMesh);
        }

        // ---- drawing, in panel units about the panel centre -----------------------------
        void Box(Panel p,float x,float y,float width,float height,Color colour,float lift=.012f)=>Plate(p,x-width/2,y+height/2,width,height,colour,lift);
        void Stroke(Panel p,Vector2 a,Vector2 b,float width,Color colour,float lift=.014f)
        {
            var along=b-a;if(along.sqrMagnitude<1e-10f)return;var side=new Vector2(-along.y,along.x).normalized*width*.5f;
            var origin=p.centre+Vector3.Cross(p.up,p.right)*lift;
            Vector3 At(Vector2 v)=>origin+p.right*v.x+p.up*v.y;
            screenGeometryTarget.Quad(At(a+side),At(b+side),At(b-side),At(a-side),colour);
        }
        static Vector2 Around(float x,float y,float radius,float degrees)=>new Vector2(x+Mathf.Sin(degrees*Mathf.Deg2Rad)*radius,y+Mathf.Cos(degrees*Mathf.Deg2Rad)*radius);
        void Ring(Panel p,float x,float y,float radius,float from,float to,float width,Color colour,int steps=28)
        {
            var last=Around(x,y,radius,from);
            for(int i=1;i<=steps;i++){var next=Around(x,y,radius,Mathf.Lerp(from,to,i/(float)steps));Stroke(p,last,next,width,colour);last=next;}
        }
        /// <summary>Lettering of the given height; align -1 left, 0 centre, 1 right.</summary>
        void Label(Panel p,float x,float y,string text,float size,Color colour,int align=0)
        {
            size*=1.06f;float width=ShipLettering.Measure(text,size),left=align<0?x:align>0?x-width:x-width/2,foot=y-size*.5f;
            var origin=p.centre+Vector3.Cross(p.up,p.right)*.018f;
            foreach(char character in text){
                if(!ShipLettering.TryGet(character,out var glyph))continue;
                if(glyph.box.width>0){
                    float x0=left+glyph.box.xMin*size,x1=left+glyph.box.xMax*size,y0=foot+glyph.box.yMin*size,y1=foot+glyph.box.yMax*size;
                    var page=glyph.uv;page.x+=ShipLettering.GlyphPage;
                    screenGeometryTarget.Glyph(origin+p.right*x0+p.up*y1,origin+p.right*x1+p.up*y1,origin+p.right*x1+p.up*y0,origin+p.right*x0+p.up*y0,page,colour);
                }
                left+=glyph.advance*size;
            }
        }
        void Frame(Panel p)
        {
            Box(p,0,0,p.width+.035f,p.height+.035f,Housing,.002f);
            Box(p,0,0,p.width+.008f,p.height+.008f,ScreenRule,.004f);
            Box(p,0,0,p.width,p.height,ScreenGlass,.006f);
            for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2)Box(p,i*(p.width/2+.011f),j*(p.height/2+.011f),.007f,.007f,ScreenAmber,.01f);
        }

        // ---- the instruments ------------------------------------------------------------
        void Attitude(Panel p,FlightData flight)
        {
            float half=p.width/2-.012f,top=p.height/2-.05f,bottom=-p.height/2+.034f,middle=(top+bottom)/2,scale=(top-bottom)/60;
            float roll=-flight.bank*Mathf.Deg2Rad;var across=new Vector2(Mathf.Cos(roll),Mathf.Sin(roll));var skyward=new Vector2(-across.y,across.x);
            var horizon=new Vector2(0,middle)-skyward*Mathf.Clamp(flight.pitch,-80,80)*scale;
            const int rows=44;float step=(top-bottom)/rows;
            for(int i=0;i<rows;i++)
            {
                float y=bottom+(i+.5f)*step;
                // Sky is where dot((x,y)-horizon, skyward) is positive; split the row there.
                float rise=(y-horizon.y)*skyward.y-horizon.x*-skyward.x;
                float split=Mathf.Abs(skyward.x)<1e-4f?(rise>0?half:-half):Mathf.Clamp(horizon.x-(y-horizon.y)*skyward.y/skyward.x,-half,half);
                Color left=Vector2.Dot(new Vector2(-half,y)-horizon,skyward)>0?SkyTone:GroundTone,right=Vector2.Dot(new Vector2(half,y)-horizon,skyward)>0?SkyTone:GroundTone;
                if(left==right){Box(p,0,y,half*2,step,left,.008f);continue;}
                Plate(p,-half,y+step/2,split+half,step,left,.008f);Plate(p,split,y+step/2,half-split,step,right,.008f);
            }
            bool Inside(Vector2 v)=>Mathf.Abs(v.x)<half-.01f&&v.y<top-.008f&&v.y>bottom+.008f;
            Vector2 At(float degrees,float x)=>horizon+skyward*degrees*scale+across*x;
            for(int degrees=-60;degrees<=60;degrees+=10)
            {
                float length=degrees==0?half*.95f:.05f;var a=At(degrees,-length);var b=At(degrees,length);
                if(!Inside(a)||!Inside(b))continue;
                Stroke(p,a,b,degrees==0?.0045f:.0026f,degrees==0?ScreenGreen:Ink);
                if(degrees!=0){var tag=At(degrees,length+.022f);if(Inside(tag))Label(p,tag.x,tag.y,Math.Abs(degrees).ToString(),.013f,Ink);}
            }
            // Fixed aircraft symbol and bank scale.
            foreach(int side in new[]{-1,1}){Stroke(p,new Vector2(side*.085f,middle),new Vector2(side*.028f,middle),.008f,ScreenAmber,.02f);Stroke(p,new Vector2(side*.028f,middle),new Vector2(side*.028f,middle-.014f),.008f,ScreenAmber,.02f);}
            Box(p,0,middle,.009f,.009f,ScreenAmber,.02f);
            float ring=(top-bottom)*.44f;
            Ring(p,0,middle,ring,-60,60,.0025f,Ink,20);
            for(int mark=-60;mark<=60;mark+=30)Stroke(p,Around(0,middle,ring,mark),Around(0,middle,ring+(mark==0?.016f:.01f),mark),.0028f,Ink);
            var tip=Around(0,middle,ring-.003f,Mathf.Clamp(-flight.bank,-60,60));
            Stroke(p,tip,Around(0,middle,ring-.022f,Mathf.Clamp(-flight.bank,-60,60)),.007f,ScreenAmber,.02f);
            // Heading tape along the top.
            float tape=p.height/2-.024f;int heading=Mathf.RoundToInt(flight.heading);
            for(int degrees=(heading/15-4)*15;degrees<=heading+60;degrees+=15)
            {
                float x=(degrees-flight.heading)*(half/55);if(Mathf.Abs(x)>half-.016f||Mathf.Abs(x)<.038f)continue;
                int wrapped=(degrees%360+360)%360;
                if(wrapped%45==0)Label(p,x,tape,wrapped==0?"N":wrapped==90?"E":wrapped==180?"S":wrapped==270?"W":wrapped.ToString(),.014f,ScreenGreen);
                else Stroke(p,new Vector2(x,tape-.006f),new Vector2(x,tape+.004f),.0025f,ScreenRule);
            }
            Label(p,0,tape,(heading%360).ToString("000"),.019f,Ink);
            float foot=-p.height/2+.017f;
            Label(p,-half,foot,"PIT "+(flight.pitch>=0?"+":"")+Number(flight.pitch),.014f,ScreenAmber,-1);
            Label(p,half,foot,"BNK "+(flight.bank>=0?"+":"")+Number(flight.bank),.014f,ScreenAmber,1);
        }

        void Dial(Panel p,float x,float y,float radius,float fraction,string title,string value,string unit)
        {
            Ring(p,x,y,radius,-135,135,.004f,ScreenRule,24);
            for(int i=0;i<=10;i++){float a=-135+i*27;Stroke(p,Around(x,y,radius,a),Around(x,y,radius-(i%5==0?.016f:.009f),a),.0028f,i>=9?ScreenRed:Ink);}
            float angle=-135+270*Mathf.Clamp01(fraction);
            Ring(p,x,y,radius-.022f,-135,angle,.006f,ScreenAmber,18);
            Stroke(p,new Vector2(x,y),Around(x,y,radius-.012f,angle),.005f,Ink,.02f);
            Box(p,x,y,.012f,.012f,ScreenAmber,.022f);
            Label(p,x,y+radius*.42f,title,.013f,ScreenGreen);
            Label(p,x,y-radius*.46f,value,.021f,Ink);
            Label(p,x,y-radius*.8f,unit,.011f,ScreenAmber);
        }
        void Dials(Panel p,FlightData flight)
        {
            float radius=p.height*.27f,y=p.height*.17f,x=p.width*.245f;
            // Both dials are logarithmic: walking pace and orbital speed stay readable.
            Dial(p,-x,y,radius,Mathf.Log10(1+flight.speed)/4,"SPD",Number(flight.speed),"M/S");
            bool far=flight.agl>=10000;
            Dial(p,x,y,radius,Mathf.Log10(1+(float)flight.agl)/6,"RAD ALT",far?Number(flight.agl/1000,"0.0"):Number(flight.agl),far?"KM":"M");
            float left=-p.width/2+.02f,right=p.width/2-.02f;
            // Vertical speed, centre zero.
            float bar=-p.height*.2f,span=p.width*.36f,climb=Mathf.Sign(flight.vertical)*Mathf.Clamp01(Mathf.Log10(1+Mathf.Abs(flight.vertical))/3);
            Box(p,0,bar,span*2,.004f,ScreenRule);for(int i=-4;i<=4;i++)Box(p,i*span/4,bar,.003f,i==0?.03f:.016f,i==0?Ink:ScreenRule);
            Box(p,climb*span/2,bar,Mathf.Abs(climb)*span,.014f,climb<0?ScreenAmber:ScreenGreen,.016f);
            Label(p,left,bar+.028f,"V/S",.012f,ScreenGreen,-1);
            Label(p,right,bar+.028f,(flight.vertical>=0?"+":"")+Number(flight.vertical),.014f,Ink,1);
            Label(p,left,-p.height*.33f,"ASL "+Metres(flight.asl),.0155f,ScreenGreen,-1);
            Label(p,left,-p.height*.42f,(flight.latitude>=0?"N":"S")+Number(Math.Abs(flight.latitude),"00.00")+"  "+(flight.longitude>=0?"E":"W")+Number(Math.Abs(flight.longitude),"000.00"),.0135f,ScreenAmber,-1);
        }

        void Radar(Panel p,FlightData flight)
        {
            float radius=Mathf.Min(p.width*.34f,p.height*.43f),x=-p.width/2+radius+.022f,y=-.006f,cell=radius*2/RadarCells;
            float sea=world!=null&&surface!=null?SimulationDefinition.oceanHeight:0;
            if(radarReady)
            {
                float low=float.MaxValue,high=float.MinValue;foreach(var h in radarHeights){low=Mathf.Min(low,h);high=Mathf.Max(high,h);}
                float relief=Mathf.Max(30,high-Mathf.Max(low,sea));
                for(int row=0;row<RadarCells;row++)for(int column=0;column<RadarCells;column++)
                {
                    float cx=(column+.5f)*cell-radius,cy=(row+.5f)*cell-radius;if(cx*cx+cy*cy>radius*radius)continue;
                    float h=radarHeights[row*RadarCells+column],t=Mathf.Clamp01((h-Mathf.Max(low,sea))/relief);
                    var colour=h<=sea?new Color(.012f,.07f,.13f):Color.Lerp(new Color(.07f,.045f,.008f),new Color(.95f,.6f,.14f),t*t);
                    // Ground at or above the ship is a collision warning.
                    if(h>flight.asl-25&&flight.agl>5)colour=new Color(.8f,.1f,.03f);
                    Box(p,x+cx,y+cy,cell*.9f,cell*.9f,colour,.01f);
                }
            }
            else Label(p,x,y-.045f,"SCANNING",.016f,ScreenAmber);
            Ring(p,x,y,radius,0,360,.004f,ScreenRule,40);Ring(p,x,y,radius*.5f,0,360,.0018f,ScreenRule,28);
            Stroke(p,new Vector2(x,y-radius),new Vector2(x,y+radius),.0012f,ScreenRule);Stroke(p,new Vector2(x-radius,y),new Vector2(x+radius,y),.0012f,ScreenRule);
            // Ship marker and the sweep arm.
            Stroke(p,new Vector2(x,y+.022f),new Vector2(x-.012f,y-.012f),.005f,Ink,.022f);Stroke(p,new Vector2(x,y+.022f),new Vector2(x+.012f,y-.012f),.005f,Ink,.022f);
            float sweep=radarCursor<0?0:radarCursor/(float)radarHeights.Length*360;
            if(radarCursor>=0)Stroke(p,new Vector2(x,y),Around(x,y,radius,sweep),.0024f,ScreenGreen,.02f);
            float north=Mathf.Repeat(-flight.heading,360);var mark=Around(x,y,radius+.013f,north);Label(p,mark.x,mark.y,"N",.015f,Ink);
            float text=x+radius+.028f,top=p.height/2-.024f,end=p.width/2-.008f;
            Label(p,text,top,"SCOPE",.013f,ScreenGreen,-1);
            Label(p,text,top-.04f,"RNG",.011f,ScreenAmber,-1);Label(p,end,top-.065f,Metres(radarRange),.013f,Ink,1);
            Label(p,text,top-.11f,"HDG",.011f,ScreenAmber,-1);Label(p,end,top-.135f,Mathf.RoundToInt(flight.heading).ToString("000"),.015f,Ink,1);
            Label(p,text,top-.18f,"GND",.011f,ScreenAmber,-1);Label(p,end,top-.205f,Metres(flight.asl-flight.agl),.013f,Ink,1);
        }

        void Column(Panel p,float x,float bottom,float height,float fraction,string title,Color colour)
        {
            const int cells=12;float step=height/cells;
            for(int i=0;i<cells;i++)Box(p,x,bottom+(i+.5f)*step,.034f,step*.7f,i<Mathf.RoundToInt(Mathf.Clamp01(fraction)*cells)?colour:ScreenDim);
            Label(p,x,bottom-.018f,title,.0115f,ScreenAmber);
            Label(p,x,bottom+height+.018f,Number(Mathf.Clamp01(fraction)*100),.0125f,Ink);
        }
        void Engines(Panel p,FlightData flight,Industrial.ShipDeck deck)
        {
            Label(p,0,p.height/2-.018f,"DRIVE",.014f,ScreenGreen);
            float bottom=-p.height/2+.046f,height=p.height-.11f;
            // A ship with a distortion ring reads its charge first.
            bool ring=deck.field.Fitted;float step=p.width*(ring?.19f:.22f),x=-step*(ring?2:1.5f);
            if(ring){Column(p,x,bottom,height,Warping?1:WarpCharge,"RING",WarpFault!=null?ScreenRed:WarpReady||Warping?ScreenGreen:ScreenAmber);x+=step;}
            Column(p,x,bottom,height,EnginePower,"MAIN",ScreenGreen);x+=step;
            Column(p,x,bottom,height,ThrusterPower,"RCS",ScreenGreen);x+=step;
            Column(p,x,bottom,height,flight.throttle,"THR",ScreenAmber);x+=step;
            float load=deck.power.supply>0?(float)(deck.power.used/deck.power.supply):1;
            Column(p,x,bottom,height,load,"PWR",load>.9f?ScreenRed:ScreenAmber);
        }

        void Annunciator(Panel p,float x,float y,float width,string text,bool lit,Color colour)
        {
            Box(p,x,y,width,.036f,lit?colour:ScreenDim);
            Label(p,x,y,text,.0125f,lit?Color.black:ScreenRule);
        }
        void Annunciators(Panel p,bool[] doors,Industrial.ShipDeck deck)
        {
            float x=p.width*.25f,width=p.width*.45f,y=p.height/2-.028f;const float step=.045f;
            Annunciator(p,-x,y,width,"LANDED",Landed||Docked,ScreenGreen);Annunciator(p,x,y,width,WarpFault!=null?"NO WARP":Warping?"WARP":WarpReady?"WARP RDY":"WARP CHG",true,WarpFault!=null?ScreenRed:WarpReady||Warping?ScreenGreen:ScreenAmber);y-=step;
            Annunciator(p,-x,y,width,"GEAR DN",GearDeployed,ScreenGreen);Annunciator(p,x,y,width,"LIGHTS T",ExternalLights,Ink);y-=step;
            Annunciator(p,-x,y,width,"ASSIST",FlightAssistEnabled,ScreenGreen);Annunciator(p,x,y,width,"ROT LOCK",RotationLocked,ScreenAmber);y-=step;
            Annunciator(p,-x,y,width,"AUTO",AutoFlightActive,ScreenAmber);Annunciator(p,x,y,width,"HATCH",doors[0]||doors[1],ScreenRed);y-=step;
            Annunciator(p,-x,y,width,"BAY",doors[2]||doors[3],ScreenRed);Annunciator(p,x,y,width,"NO PWR",deck.power.unwired.Count+deck.power.starved.Count>0,ScreenRed);y-=step;
            bool vented=doors[0]&&doors[1]||doors[2]&&doors[3];
            Annunciator(p,0,y,p.width*.95f,vented?"CABIN VENTED":"CABIN PRESSURE OK",true,vented?ScreenRed:ScreenGreen);
        }

        void PowerStation(Panel p,Industrial.ShipDeck deck)
        {
            double supply=deck.power.supply,used=deck.power.used;int dark=deck.power.unwired.Count+deck.power.starved.Count;
            float load=supply>0?(float)(used/supply):1,left=-p.width/2+.04f;
            Label(p,left,p.height/2-.04f,"REACTOR AND POWER",.034f,ScreenAmber,-1);
            float radius=p.height*.28f,x=-p.width*.3f,y=-p.height*.08f;
            Ring(p,x,y,radius,-135,135,.014f,ScreenDim);Ring(p,x,y,radius,-135,-135+270*Mathf.Clamp01(load),.022f,load>.9f?ScreenRed:ScreenGreen);
            Label(p,x,y,Number(load*100)+"%",.05f,Ink);Label(p,x,y-radius*.75f,"LOAD",.024f,ScreenAmber);
            float text=-p.width*.02f,row=p.height*.2f;
            Label(p,text,row,"OUTPUT "+Number(supply)+" KW",.03f,ScreenGreen,-1);
            Label(p,text,row-.075f,"DRAW "+Number(used)+" KW",.03f,ScreenGreen,-1);
            Label(p,text,row-.15f,"SPARE "+Number(Math.Max(0,supply-used))+" KW",.03f,ScreenGreen,-1);
            Label(p,text,row-.24f,dark>0?dark+" UNPOWERED":"ALL POWERED",.03f,dark>0?ScreenRed:ScreenAmber,-1);
        }

        static readonly string[] DriveOrder={"fusion","engine-heavy","engine","ion","lift-heavy","lift","thruster"};
        /// <summary>The hull plan inside its warp bubble, and every drive the ship has, most capable first.</summary>
        void DriveConsole(Panel p,Industrial.ShipDeck deck)
        {
            var field=deck.field;var grid=deck.grid;float left=-p.width/2+.03f,top=p.height/2-.035f,plan=p.height*.43f,px=-p.width/2+plan+.035f,py=-.03f;
            Label(p,left,top,field.Fitted?"DISTORTION DRIVE":"DRIVES",.03f,ScreenAmber,-1);
            // The bow points to the right. Without a bubble the plan fits the ship instead.
            double cx=field.x,cz=field.z,span=Math.Max(field.radius,field.reach);
            if(field.powered==0){cx=(deck.minX+deck.maxX)*.5;cz=(deck.minZ+deck.maxZ)*.5;span=Math.Max(deck.maxX-deck.minX,deck.maxZ-deck.minZ)*.5+8;}
            float scale=plan*.94f/(float)span;
            foreach(var part in grid.blueprint.parts)
            {
                var spec=Industrial.ShipParts.Find(part.part);if(grid.Part(part.id)!=part||spec.kind==Industrial.ShipPartKind.Cable)continue;
                bool coil=Industrial.ShipField.Segments(part.part)>0,dark=deck.power.unwired.Contains(part.id)||deck.power.starved.Contains(part.id);
                foreach(var cell in Industrial.ShipGrid.Cells(part))
                {
                    var at=Industrial.ShipDeck.Centre(cell);double dx=at.x-cx,dz=at.z-cz;
                    bool outside=field.powered>0&&dx*dx+dz*dz+(at.y-field.y)*(at.y-field.y)>field.radius*field.radius;
                    var colour=dark||outside?ScreenRed:coil?ScreenGreen:spec.kind==Industrial.ShipPartKind.Room?new Color(.75f,.42f,.06f):ScreenRule;
                    Box(p,px+(float)dz*scale,py-(float)dx*scale,3*scale*.86f,3*scale*.86f,colour,coil?.017f:spec.kind==Industrial.ShipPartKind.Room?.014f:.01f);
                }
            }
            if(field.powered>0)Ring(p,px,py,(float)field.radius*scale,0,360,Warping?.008f:.004f,field.Encloses?ScreenGreen:ScreenRed,48);
            float x=px+plan+.03f,y=top-.055f,end=p.width/2-.03f;int columns=Mathf.FloorToInt((end-x)/(.025f*6/7));
            if(field.Fitted)
            {
                Label(p,x,y,Warping?"BUBBLE UP":field.fault!=null?"NO WARP":WarpReady?"READY - HOLD K":"CHARGING",.028f,field.fault!=null?ScreenRed:WarpReady||Warping?ScreenGreen:ScreenAmber,-1);y-=.045f;
                const int cells=16;float wide=(end-x)/cells;for(int i=0;i<cells;i++)Box(p,x+(i+.5f)*wide,y,wide*.76f,.026f,i<Mathf.FloorToInt((Warping?1:WarpCharge)*cells+.001f)?WarpReady||Warping?ScreenGreen:ScreenAmber:ScreenDim);y-=.045f;
                if(field.fault!=null)y=Lines(p,x,y,field.fault,.025f,ScreenRed,columns)-.006f;
                else{Label(p,x,y,"BUBBLE "+Number(field.radius)+" M",.025f,Ink,-1);Label(p,x,y-.038f,"SHIP "+Number(field.reach,"0.0")+" M",.025f,Ink,-1);Label(p,x,y-.076f,"FILLS IN "+Number(field.chargeSeconds)+" S",.025f,Ink,-1);y-=.118f;}
                Label(p,x,y,"COILS "+field.powered+"/"+field.segments,.025f,field.powered<field.segments?ScreenRed:ScreenGreen,-1);y-=.04f;
            }
            foreach(var id in DriveOrder)
            {
                int fitted=0,lit=0;foreach(var part in grid.blueprint.parts)if(part.part==id&&grid.Part(part.id)==part){fitted++;if(deck.power.powered.Contains(part.id))lit++;}
                if(fitted==0||y<-p.height/2+.03f)continue;
                string name=id=="engine"?"ROCKET":id=="engine-heavy"?"HEAVY":id=="thruster"?"RCS":id=="lift"?"LIFT":id=="lift-heavy"?"HVY LIFT":id.ToUpperInvariant();
                Label(p,x,y,name,.025f,ScreenAmber,-1);Label(p,end,y,lit+"/"+fitted,.025f,lit<fitted?ScreenRed:ScreenGreen,1);y-=.04f;
            }
            if(!field.Fitted&&y>-p.height/2+.03f)Label(p,x,y,"NO WARP RING",.025f,ScreenRule,-1);
        }
    }
}
