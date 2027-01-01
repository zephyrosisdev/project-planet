using System;
using UnityEngine;
using UnityEngine.UIElements;
namespace MassiveArmy.Planetary {
    public static class PlanetFlightInstrumentMath {
        public static bool Bank(Quaternion rotation,Vector3 radialUp,out float degrees){var forward=rotation*Vector3.forward;var level=Vector3.ProjectOnPlane(radialUp,forward);degrees=0;if(level.sqrMagnitude<.0001f)return false;degrees=Vector3.SignedAngle(level,rotation*Vector3.up,forward);return true;}
        public static double TapeStep(double altitude)=>Math.Pow(10,Math.Max(1,Math.Floor(Math.Log10(Math.Max(100,Math.Abs(altitude))))-1));
        internal static double VerticalSpeed(Double3 radial,Double3 velocity)=>(radial.x*velocity.x+radial.y*velocity.y+radial.z*velocity.z)/Math.Max(1,radial.Magnitude);
        internal static bool TryProgradeDirection(Double3 velocity,Quaternion cameraRotation,out Vector3 direction){
            direction=default;
            double speed=velocity.Magnitude;
            if(!(speed>1)||double.IsInfinity(speed))return false;
            direction=Double3.Rotate(Quaternion.Inverse(cameraRotation),velocity*(1/speed)).Float;
            return true;
        }
    }
    public sealed partial class PlanetSpacecraft {
        readonly Label[] altitudeGraduations=new Label[5];Label altimeterLabel,bankLabel,flightSpeedLabel,headingLabel;int instrumentPlanet=-1;float nextInstrumentReference;
        internal bool IsLocalOrbitReference(int node)
        {
            FlightReference(out var radial, out _, out double radius, out _);
            return node >= 0 && node == instrumentPlanet && radial.Magnitude <= radius * 20;
        }
        void BuildFlightInstruments(VisualElement root){for(int i=0;i<altitudeGraduations.Length;i++){var mark=altitudeGraduations[i]=PilotLabel(root,"",11);mark.style.position=UnityEngine.UIElements.Position.Absolute;mark.style.width=60;mark.style.unityTextAlign=TextAnchor.MiddleRight;}altimeterLabel=PilotLabel(root,"",14);bankLabel=PilotLabel(root,"",13);flightSpeedLabel=PilotLabel(root,"",13);headingLabel=PilotLabel(root,"",13);headingLabel.style.unityTextAlign=TextAnchor.MiddleCenter;headingLabel.style.width=220;foreach(var label in new[]{altimeterLabel,bankLabel,flightSpeedLabel,headingLabel}){label.style.position=UnityEngine.UIElements.Position.Absolute;label.style.color=new Color(.3f,1,.75f);}altimeterLabel.name="pilot-altimeter";bankLabel.name="pilot-bank";flightSpeedLabel.name="pilot-velocity";}
        internal void FlightReference(out Double3 radial,out Double3 velocity,out double radius,out string name){
            var definition=SimulationDefinition;
            var flight=FlightReadoutPose;
            radial=flight.position;velocity=flight.linearVelocity;radius=definition.radius;name=definition.displayName;
            var model=FlightGalaxy;
            int sourceNode=model?.NodeFor(definition)??-1;
            if(sourceNode<0)return;
            var source=model.Current[sourceNode];
            // Round a star the ship steers by the star, not by whichever planet passes closest.
            if(HoldingStar){instrumentPlanet=orbitHoldNode;nextInstrumentReference=0;}
            else if(Time.unscaledTime>=nextInstrumentReference||instrumentPlanet<0){
                nextInstrumentReference=Time.unscaledTime+.2f;
                double closest=double.MaxValue;
                foreach(int node in model.HoleNodes){
                    double distance=(flight.position+(source.position-model.Current[node].position)).Magnitude-model.Nodes[node].radius;
                    if(distance<closest){closest=distance;instrumentPlanet=node;}
                }
                foreach(int node in model.WhiteNodes){
                    double distance=(flight.position+(source.position-model.Current[node].position)).Magnitude-model.Nodes[node].radius;
                    if(distance<model.Nodes[node].radius*19&&distance<closest){closest=distance;instrumentPlanet=node;}
                }
                // A mouth is too light to steer by until the ship is beside it.
                foreach(int node in model.MouthNodes){
                    double distance=(flight.position+(source.position-model.Current[node].position)).Magnitude-model.Nodes[node].radius;
                    if(distance<model.Nodes[node].radius*19&&distance<closest){closest=distance;instrumentPlanet=node;}
                }
                foreach(int node in model.PlanetNodes){
                    double distance=(flight.position+(source.position-model.Current[node].position)).Magnitude-model.Nodes[node].radius;
                    if(distance<closest){closest=distance;instrumentPlanet=node;}
                }
            }
            if(instrumentPlanet<0)return;
            var target=model.Current[instrumentPlanet];
            // Subtract the celestial origins before adding ship-local values.
            radial=flight.position+(source.position-target.position);
            velocity=flight.linearVelocity+(source.velocity-target.velocity);
            radius=model.Nodes[instrumentPlanet].radius;name=NavigationKnown(model,instrumentPlanet)?model.Nodes[instrumentPlanet].name:"Unidentified";
        }
        void UpdateFlightInstruments(Vector2 centre,Double3 radial,Double3 velocity,double radius,string name){if(altimeterLabel==null)return;double altitude=radial.Magnitude-radius;var up=radial.Float.normalized;bool near=altitude<radius*20;var tint=new Color(.3f,1,.75f,.8f);var draw=progradeDrawing.Lines;
            void Line(Vector2 a,Vector2 b)=>draw.Add((a,b,tint));
            double verticalSpeed=PlanetFlightInstrumentMath.VerticalSpeed(radial,velocity);
            float tapeX=centre.x+230;altimeterLabel.style.left=tapeX+12;altimeterLabel.style.top=centre.y-30;altimeterLabel.text=near?$"ALT {Distance(altitude)}\n{name}\nASL · V/S {FormatFlightSpeed(verticalSpeed)}":"ALT —\nOutside planetary range";
            Line(new Vector2(tapeX,centre.y-120),new Vector2(tapeX,centre.y+120));double step=PlanetFlightInstrumentMath.TapeStep(altitude),first=Math.Floor(altitude/step);
            if(near)for(int i=-5;i<=5;i++){float y=centre.y-(float)((first+i-altitude/step)*24);Line(new Vector2(tapeX-((i+(long)first)%5==0?14:7),y),new Vector2(tapeX,y));}
            for(int i=0;i<altitudeGraduations.Length;i++){double value=(first+(i-2)*2)*step;var mark=altitudeGraduations[i];mark.style.display=near?DisplayStyle.Flex:DisplayStyle.None;mark.style.left=tapeX-80;mark.style.top=centre.y-(float)((value-altitude)/step*24)-7;mark.text=Distance(value);}
            Line(new Vector2(tapeX-20,centre.y-6),new Vector2(tapeX-10,centre.y));Line(new Vector2(tapeX-10,centre.y),new Vector2(tapeX-20,centre.y+6));
            bool bankValid=near&&PlanetFlightInstrumentMath.Bank(pose.rotation,up,out _);PlanetFlightInstrumentMath.Bank(pose.rotation,up,out float bank);bankLabel.style.left=centre.x-75;bankLabel.style.top=centre.y-210;bankLabel.text=bankValid?$"BANK {bank:+0.0;-0.0;0.0}°":"BANK —";
            const float rollRadius=100;var rollCentre=centre+Vector2.up*20;for(int i=-60;i<=60;i+=15){float angle=i*Mathf.Deg2Rad;var normal=new Vector2(Mathf.Sin(angle),-Mathf.Cos(angle));Line(rollCentre+normal*rollRadius,rollCentre+normal*(rollRadius+(i%30==0?10:5)));}
            if(bankValid){float angle=-bank*Mathf.Deg2Rad;var normal=new Vector2(Mathf.Sin(angle),-Mathf.Cos(angle));var tip=rollCentre+normal*rollRadius;var tangent=new Vector2(-normal.y,normal.x);Line(tip,tip+normal*12+tangent*6);Line(tip,tip+normal*12-tangent*6);}
            // Pitch ladder on the horizon, and a heading tape above the bank scale.
            headingLabel.style.display=bankValid?DisplayStyle.Flex:DisplayStyle.None;
            if(bankValid){
                var forward=pose.rotation*Vector3.forward;float pitch=Mathf.Asin(Mathf.Clamp(Vector3.Dot(forward,up),-1,1))*Mathf.Rad2Deg,roll=bank*Mathf.Deg2Rad;
                var across=new Vector2(Mathf.Cos(roll),Mathf.Sin(roll));var skyward=new Vector2(Mathf.Sin(roll),-Mathf.Cos(roll));
                for(int degrees=-60;degrees<=60;degrees+=10){
                    float offset=(degrees-pitch)*6;if(Mathf.Abs(offset)>130)continue;
                    var middle=centre+skyward*offset;float inner=degrees==0?55:26,outer=degrees==0?190:64;
                    foreach(int side in new[]{-1,1}){
                        Line(middle+across*side*inner,middle+across*side*outer);
                        if(degrees!=0)Line(middle+across*side*outer,middle+across*side*outer-skyward*Mathf.Sign(degrees)*7);
                    }
                }
                var north=Vector3.ProjectOnPlane(Vector3.up,up).normalized;var ahead=Vector3.ProjectOnPlane(forward,up);
                float heading=north.sqrMagnitude>.5f&&ahead.sqrMagnitude>1e-5f?Mathf.Repeat(Vector3.SignedAngle(north,ahead,up),360):0,tapeY=centre.y-245;
                for(int degrees=Mathf.CeilToInt((heading-45)/5)*5;degrees<=heading+45;degrees+=5){
                    float x=centre.x+(degrees-heading)*3;bool major=(degrees%15+15)%15==0;
                    Line(new Vector2(x,tapeY),new Vector2(x,tapeY+(major?10:5)));
                }
                Line(new Vector2(centre.x,tapeY+13),new Vector2(centre.x-6,tapeY+21));Line(new Vector2(centre.x,tapeY+13),new Vector2(centre.x+6,tapeY+21));
                string point=new[]{"N","NE","E","SE","S","SW","W","NW"}[Mathf.RoundToInt(heading/45)%8];
                headingLabel.style.left=centre.x-110;headingLabel.style.top=tapeY-22;headingLabel.text=$"HDG {Mathf.RoundToInt(heading)%360:000}° {point} · PITCH {pitch:+0;-0;0}°";
            }
            float speed=(float)velocity.Magnitude;flightSpeedLabel.style.left=centre.x+155;flightSpeedLabel.style.top=centre.y+132;flightSpeedLabel.text=$"{FormatFlightSpeed(speed)}\nPLANET FRAME";

        }
    }
}
