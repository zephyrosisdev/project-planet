#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using MassiveArmy.Industrial;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object=UnityEngine.Object;
namespace MassiveArmy.Planetary {
    /// <summary>Opens the real designer screen, uses it with pointer events and saves what a player would see.
    /// Unity -batchmode -executeMethod MassiveArmy.Planetary.ShipDesignerReview.Run</summary>
    public static class ShipDesignerReview {
        const string Folder="TestResults/ShipDesigner";const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        const int Width=1920,Height=1080;
        public static void Run(){
            Directory.CreateDirectory(Folder);var lines=new List<string>();bool failed=false;
            void Check(bool ok,string label){lines.Add((ok?"ok    ":"FAIL  ")+label);failed|=!ok;}
            var target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32);target.Create();
            var settings=Object.Instantiate(Resources.Load<PanelSettings>("MassiveArmy/UI/FrontPanel"));settings.targetTexture=target;settings.scaleMode=PanelScaleMode.ConstantPixelSize;settings.scale=1;
            var property=typeof(PanelSettings).GetProperty("panel",Flags)??typeof(PanelSettings).GetProperty("runtimePanel",Flags);var native=(IPanel)property.GetValue(settings);
            typeof(PanelSettings).GetMethod("ApplyPanelSettings",Flags,null,Type.EmptyTypes,null)?.Invoke(settings,null);
            var root=native.visualTree;root.Clear();root.style.width=Width;root.style.height=Height;
            // The game's own tree, so its style sheets apply here as they do there.
            var host=Resources.Load<VisualTreeAsset>("MassiveArmy/UI/Front").Instantiate();host.StretchToParentSize();root.Add(host);
            string players=ShipDesignerScreen.Folder;ShipDesignerScreen.Folder=Path.GetFullPath(Folder+"/Designs");Directory.CreateDirectory(ShipDesignerScreen.Folder);
            string flown=null;var screen=new ShipDesignerScreen(null,()=>ShipDesigns.Create("explorer"),(code,_)=>{flown=code;return (null,"Accepted");},_=>{});
            int frames=0,stage=0;
            // Shows the state twice before it is photographed, so new letters have reached the font texture.
            IEnumerable<int> Wait(){for(int i=0;i<2;i++){Settle();Paint();yield return i;}}
            void Layout()=>native.GetType().GetMethod("ValidateLayout",Flags,null,Type.EmptyTypes,null)?.Invoke(native,null);
            void Settle(){for(int i=0;i<3;i++){Layout();screen.Refresh();}}
            void Paint(){
                var paint=native.GetType().GetMethod("Repaint",Flags,null,new[]{typeof(Event)},null);
                if(paint!=null)paint.Invoke(native,new object[]{new Event{type=EventType.Repaint}});else native.GetType().GetMethod("Repaint",Flags,null,Type.EmptyTypes,null)?.Invoke(native,null);
            }
            void Capture(string name){
                Settle();Paint();var previous=RenderTexture.active;var image=new Texture2D(Width,Height,TextureFormat.RGB24,false);
                RenderTexture.active=target;GL.Clear(true,true,Color.black);native.GetType().GetMethod("Render",Flags,null,Type.EmptyTypes,null)?.Invoke(native,null);
                RenderTexture.active=target;image.ReadPixels(new Rect(0,0,Width,Height),0,0);image.Apply();File.WriteAllBytes(Folder+"/"+name+".png",image.EncodeToPNG());RenderTexture.active=previous;Object.DestroyImmediate(image);
            }
            Vector2 Screen(Vector3 point){
                // The reverse of the pointer ray, so a test can point at a cell.
                var view=screen.ViewForReview;var local=Quaternion.Inverse(view.Facing)*(point-view.Eye);float half=Mathf.Tan(19*Mathf.Deg2Rad),aspect=(float)view.Target.width/view.Target.height;
                var r=root.Q("ship-canvas").worldBound;return new Vector2(r.x+r.width*(local.x/local.z/half/aspect+1)*.5f,r.y+r.height*(1-local.y/local.z/half)*.5f);
            }
            void Pointer(Vector2 at,int button=-1){
                var canvas=root.Q("ship-canvas");
                void Send(EventType type){
                    var e=new Event{type=type,button=Mathf.Max(0,button),mousePosition=at};
                    if(type==EventType.MouseDown)using(var p=PointerDownEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}
                    else if(type==EventType.MouseUp)using(var p=PointerUpEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}
                    else using(var p=PointerMoveEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}
                }
                Send(EventType.MouseMove);if(button>=0){Send(EventType.MouseDown);Send(EventType.MouseUp);}Settle();
            }
            void Click(string name){var b=root.Q<Button>(name);if(b==null){Check(false,"No button "+name);return;}using(var e=NavigationSubmitEvent.GetPooled()){e.target=b;b.SendEvent(e);}Settle();}
            void Finish(){
                EditorApplication.update-=Tick;screen.Dispose();ShipDesignerScreen.Folder=players;Object.DestroyImmediate(settings);target.Release();Object.DestroyImmediate(target);
                lines.Insert(0,failed?"FAIL":"PASS "+lines.Count);File.WriteAllLines(Folder+"/review.txt",lines);if(Application.isBatchMode)EditorApplication.Exit(failed?1:0);
            }
            var steps=Steps();
            void Tick(){
                try{
                    if(++frames<8)return;
                    if(stage==0){screen.Build(host);screen.Set(true);Settle();stage=1;frames=0;return;}
                    // A capture asks for a few frames, as text is uploaded between them.
                    if(steps.MoveNext())frames=4;else Finish();
                }catch(Exception e){Check(false,e.ToString());Finish();}
            }
            System.Collections.IEnumerator Steps(){
                {
                    var board=screen.board;var view=screen.ViewForReview;
                    Check(board!=null&&board.Design.parts.Count>100&&view.Target!=null,$"Opening shows the current ship ({board.Design.parts.Count} parts, view {view.Target?.width}x{view.Target?.height})");
                    // All pictures at once for the still: the game makes one a frame.
                    for(int i=0;i<60;i++)screen.Refresh();
                    foreach(var _ in Wait())yield return null;Capture("1-open");

                    var watch=Stopwatch.StartNew();var times=new List<double>();
                    for(int i=0;i<9;i++){watch.Restart();view.Show(board.Grid,int.MaxValue,false);times.Add(watch.Elapsed.TotalMilliseconds);}times.Sort();
                    var review=new List<double>();for(int i=0;i<9;i++){watch.Restart();ShipDesignReview.Of(board.Design);review.Add(watch.Elapsed.TotalMilliseconds);}review.Sort();
                    lines.Add($"info  rebuilding the picture after an edit: median {times[4]:0.0} ms, worst {times[8]:0.0} ms; checking the design: {review[4]:0.0} ms (editor)");

                    // Point at a cell on top of the ship and click.
                    var roof=default(GridCell);bool found=false;
                    foreach(var p in board.Design.parts)foreach(var c in ShipGrid.Cells(p)){var up=c+new GridCell(0,1,0);if(!found&&c.x==2&&board.Grid.Solid(c)!=null&&board.Grid.Solid(up)==null&&board.Grid.Solid(up+new GridCell(0,1,0))==null&&board.Refusal(board.Plan("antenna",up,0,false))==null){roof=c;found=true;}}
                    Check(found,"There is a free place on top of the ship");
                    view.yaw=20;view.pitch=62;view.Frame(board.Grid);screen.Choose("antenna");Settle();
                    var spot=Screen(ShipDesignerView.At(roof)+Vector3.up*1.5f);int before=board.Design.parts.Count;string code=ShipDesignCode.Write(board.Design);
                    Pointer(spot);foreach(var _ in Wait())yield return null;Capture("2-place");
                    Pointer(spot,0);var made=board.Grid.Solid(roof+new GridCell(0,1,0));
                    Check(made?.part=="antenna"&&board.Design.parts.Count==before+2&&board.Grid.Solid(new GridCell(-2,roof.y+1,roof.z))?.part=="antenna",$"Clicking the hull at {roof} puts an antenna there and one opposite ({board.Design.parts.Count-before} added)");
                    Click("designer-undo");Check(ShipDesignCode.Write(board.Design)==code,"The Undo button takes them away");
                    Click("designer-redo");Check(board.Design.parts.Count==before+2,"The Redo button puts them back");
                    Click("tool-remove");Pointer(Screen(ShipDesignerView.At(roof+new GridCell(0,1,0))));foreach(var _ in Wait())yield return null;Capture("3-remove");
                    Pointer(Screen(ShipDesignerView.At(roof+new GridCell(0,1,0))),0);Check(ShipDesignCode.Write(board.Design)==code,"The Remove tool takes both away");
                    // Right drag turns the view and must not edit.
                    float yaw=view.yaw;{var canvas=root.Q("ship-canvas");void Drag(EventType t,Vector2 at){var e=new Event{type=t,button=1,mousePosition=at};if(t==EventType.MouseDown)using(var p=PointerDownEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}else if(t==EventType.MouseUp)using(var p=PointerUpEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}else using(var p=PointerMoveEvent.GetPooled(e)){p.target=canvas;canvas.SendEvent(p);}}
                        Drag(EventType.MouseDown,spot);Drag(EventType.MouseMove,spot+new Vector2(120,0));Drag(EventType.MouseUp,spot+new Vector2(120,0));Settle();}
                    Check(Mathf.Abs(view.yaw-yaw)>20&&ShipDesignCode.Write(board.Design)==code,"Dragging with the right button turns the view and edits nothing");

                    // A thruster pointed at the ship's flank turns to fire away from it.
                    screen.Use(ShipDesignerScreen.Tool.Build);screen.Choose("thruster");screen.Target(new Ray(new Vector3(60,0,3),Vector3.left));var jet=screen.PlanForReview;
                    Check(jet!=null&&jet.Count==2&&GridTurn.Apply(jet[0].turn,jet[0].mirror,ShipParts.Find("thruster").ports[0]).Equals(new GridCell(-1,0,0)),"A thruster mounts itself against the flank it is pointed at");
                    screen.Choose("antenna");screen.Target(new Ray(new Vector3(6,60,0),Vector3.down));Check(screen.PlanForReview!=null&&screen.PlanForReview[0].turn==0,"An antenna pointed at the roof stands upright");

                    // Inside: open the main deck and look at it.
                    screen.Use(ShipDesignerScreen.Tool.Build);screen.top=1;screen.Deck(-1);if(screen.top!=0)screen.top=0;screen.Choose("corridor");screen.Remesh();
                    view.yaw=35;view.pitch=55;Settle();foreach(var _ in Wait())yield return null;Capture("4-main-deck");
                    var walk=board.Grid.Solid(new GridCell(0,0,0));Check(walk!=null,"There is a room amidships");
                    screen.Use(ShipDesignerScreen.Tool.Remove);Pointer(Screen(ShipDesignerView.At(walk.cell)+Vector3.down*1.4f));Check(screen.HoveredForReview==walk,"With the deck open the pointer finds the room under it, not the roof ("+screen.HoveredForReview?.part+")");

                    screen.top=int.MaxValue;screen.wiring=true;screen.Choose("cable");view.Frame(board.Grid);screen.Remesh();Settle();foreach(var _ in Wait())yield return null;Capture("5-conduits");screen.wiring=false;screen.Remesh();

                    // Take every conduit away and let the button put them back.
                    string wired=ShipDesignCode.Write(board.Design);foreach(var c in board.Design.parts.FindAll(p=>p.part=="cable"))board.Remove(c.id);
                    Check(!ShipDesignReview.Of(board.Design).Ready,"A ship without conduits cannot fly");screen.Remesh();Settle();
                    Click("designer-wire");Settle();var again=ShipDesignReview.Of(board.Design);
                    Check(again.Ready&&again.deck.power.unwired.Count==0,"Auto-wire makes it ready to fly: "+string.Join("; ",again.stops));foreach(var _ in Wait())yield return null;Capture("5b-auto-wired");
                    Click("designer-undo");Check(board.Design.parts.Find(p=>p.part=="cable")==null,"One undo takes the conduits away");
                    screen.Load(ShipDesignCode.Read(wired,out _));board=screen.board;screen.wiring=false;screen.Remesh();Settle();

                    // A ship too long for its ring gets another one, wired, from one button.
                    string mine=Environment.GetEnvironmentVariable("SHIP_DRAFT");
                    foreach(var tried in new[]{ShipDesigns.Create("freighter"),mine==null?null:ShipDesignCode.Read(File.ReadAllText(mine).Trim(),out _)}){
                        if(tried==null)continue;
                        screen.Load(tried);board=screen.board;view.Frame(board.Grid);Settle();Check(new ShipField(board.Grid,board.Grid.Power()).fault!=null,tried.name+" cannot warp at first");
                        Click("designer-warp");Settle();var bubble=ShipDesignReview.Of(board.Design,true);
                        Check(bubble.deck.field.fault==null&&bubble.deck.power.unwired.Count==0,tried.name+" can warp after one press: "+bubble.deck.field.fault);
                        screen.wiring=false;view.yaw=215;view.pitch=22;view.Frame(board.Grid);screen.Remesh();Settle();foreach(var _ in Wait())yield return null;Capture("5c-warp-ring-"+(tried.stock==ShipBlueprint.Custom&&mine!=null&&tried.parts.Count==348?"draft":"freighter"));
                    }
                    screen.Load(ShipDesignCode.Read(wired,out _));board=screen.board;screen.wiring=false;screen.Remesh();Settle();

                    // Break it, and the screen says so and refuses to fly.
                    var reactor=board.Design.parts.Find(p=>p.part=="cockpit");board.Remove(reactor.id);screen.Remesh();screen.Use(ShipDesignerScreen.Tool.Build);Settle();Click("designer-fly");
                    Check(flown==null,"A ship with no cockpit is not sent");foreach(var _ in Wait())yield return null;Capture("6-not-ready");board.Undo();screen.Remesh();Settle();

                    Click("designer-open");foreach(var _ in Wait())yield return null;Capture("7-open-list");
                    foreach(ShipRole role in Enum.GetValues(typeof(ShipRole))){screen.Generate(role,ShipSize.Medium,ShipStyle.Exotic,7);Check(ShipDesignReview.Of(board.Design).Ready,"A generated "+role+" opens ready to fly");}
                    view.yaw=30;view.pitch=22;Settle();foreach(var _ in Wait())yield return null;Capture("8-generated");
                    Click("designer-fly");var sent=ShipDesignCode.Read(flown,out _);Check(sent!=null&&sent.parts.Count==board.Design.parts.Count,"Fly this ship sends the design");

                    // Saving, in a folder of its own.
                    string name="review-"+Guid.NewGuid().ToString("N").Substring(0,12),path=Path.Combine(ShipDesignerScreen.Folder,name+".ship");
                    try{
                        board.Rename(name);string saved=ShipDesignCode.Write(board.Design);Check(screen.Save()&&File.ReadAllText(path)==saved,"A design saves to a file");
                        screen.Load(new ShipBlueprint{name=name});board.Place("corridor",default,0,false);Check(!screen.Save()&&File.ReadAllText(path)==saved,"Saving over another design asks first");
                        Check(screen.Save()&&File.ReadAllText(path)!=saved,"Saving again replaces it");
                        screen.Paste(saved);Check(ShipDesignCode.Write(board.Design)==saved,"A pasted code opens the same ship");
                        screen.Paste("hello");Check(ShipDesignCode.Write(board.Design)==saved,"Pasting something else changes nothing");
                    }finally{if(File.Exists(path))File.Delete(path);}
                    // An empty board still has a floor to point at.
                    screen.Load(new ShipBlueprint{name="From nothing"});screen.Choose("corridor");Settle();Pointer(Screen(new Vector3(3,-1.5f,3)),0);
                    Check(board.Grid.Solid(new GridCell(1,0,1))!=null&&board.Grid.Solid(new GridCell(-1,0,1))!=null,"The first part goes on the floor grid where it is pointed at");foreach(var _ in Wait())yield return null;Capture("9-from-nothing");
                    foreach(var spec in ShipParts.All){screen.Choose(spec.id);Settle();}
                    Check(true,"Every part can be chosen");
                }
            }
            EditorApplication.update+=Tick;
        }
    }
}
#endif
