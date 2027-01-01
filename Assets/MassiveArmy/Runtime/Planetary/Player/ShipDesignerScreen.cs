using System;
using System.Collections.Generic;
using System.IO;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
namespace MassiveArmy.Planetary {
    /// <summary>The full-screen ship designer, shared by offline and online play. It edits a copy; the ship only changes when
    /// the owner flies the design, through whichever authority <c>fly</c> speaks to.</summary>
    internal sealed class ShipDesignerScreen:IDisposable {
        internal enum Tool {Build,Remove,Switch}
        static readonly Color Ink=new Color(.86f,.83f,.76f),Quiet=new Color(.60f,.58f,.52f),Amber=new Color(1,.62f,.22f),Red=new Color(1,.42f,.32f),
            Board=new Color(.075f,.073f,.069f),Key=new Color(.135f,.131f,.122f),Chosen=new Color(.36f,.19f,.05f);
        static readonly string[] Families={"Interiors","Hull and shape","Functional","Power"};
        const string Draft="Unsaved draft",Controls="Left click: use tool    Right drag: turn view    Middle drag: slide    Wheel: zoom\nR turn    T tip    G roll    F flip    X remove    V switch    B build    Q copy part    C conduits    W auto-wire    E fit warp ring    L fit lift jets    M mirror    PgUp / PgDn deck    Home whole ship    Ctrl+Z / Ctrl+Y";

        readonly RtsUiController ui;readonly Func<ShipBlueprint> current;readonly Func<string,ShipDeck,(string error,string done)> fly;readonly Action<bool> opened;
        readonly ShipDesignerView view=new ShipDesignerView();readonly Dictionary<string,Texture2D> pictures=new Dictionary<string,Texture2D>();
        internal ShipDesigner board;ShipDesignReview review;
        internal Tool tool;internal string part="corridor";internal int turn,chambers;internal bool flip,wiring;bool turned;
        /// <summary>Highest deck shown; int.MaxValue shows the whole ship.</summary>
        internal int top=int.MaxValue;
        string family=Families[0],message="",replacing;bool messageBad;int shown=-1,nextPicture;
        VisualElement root,canvas,parts,stats,openList;Label title,status,partName;TextField name;Button autowire,warpfit,liftfit,build,remove,switcher,mirror,conduits,deck,undo,redo;
        readonly Dictionary<string,Button> tiles=new Dictionary<string,Button>(),tabs=new Dictionary<string,Button>();
        readonly Dictionary<string,Image> images=new Dictionary<string,Image>();
        DropdownField role,size,style;
        bool redraw=true,remesh=true,reghost=true;Vector2 pointer;bool inside;int held=-1;Vector2 pressedAt,last;bool dragged;ShipPart hovered;List<ShipPart> plan;string refusal;
        internal bool Open {get;private set;}
        internal ShipDesignerView ViewForReview=>view;internal ShipPart HoveredForReview=>hovered;internal void Remesh()=>remesh=true;internal List<ShipPart> PlanForReview=>plan;
        static ShipDesignerScreen active;static int closedFrame=-1;
        /// <summary>True while a designer is open, and for the rest of the frame that closed it, so one Escape closes one thing.</summary>
        internal static bool CapturesInput=>active!=null||closedFrame==Time.frameCount;
        static string folder;
        internal static string Folder {get=>folder??=Path.Combine(Application.persistentDataPath,"ShipDesigns");set=>folder=value;}

        /// <param name="fly">Takes a design code and its deck; returns why not, or what to say once it is accepted or sent.</param>
        internal ShipDesignerScreen(Transform parent,Func<ShipBlueprint> current,Func<string,ShipDeck,(string error,string done)> fly,Action<bool> opened){
            this.current=current;this.fly=fly;this.opened=opened;
            if(parent==null)return;
            ui=new RtsUiController(parent,Build,()=>{},()=>false);ui.SetSortOrder(60);ui.Attach();
        }

        // ---- Layout
        static T Styled<T>(T e,Color? ink=null,int size=14) where T:VisualElement{e.style.color=ink??Ink;e.style.fontSize=Mathf.Round(size*1.14f);return e;}
        static Label Text(VisualElement into,string text,Color? ink=null,int size=14){var l=Styled(new Label(text),ink,size);l.style.whiteSpace=WhiteSpace.Normal;l.pickingMode=PickingMode.Ignore;into.Add(l);return l;}
        static void Square(VisualElement e,Color back){
            e.style.backgroundColor=back;e.style.borderTopWidth=e.style.borderBottomWidth=e.style.borderLeftWidth=e.style.borderRightWidth=0;
            e.style.borderTopLeftRadius=e.style.borderTopRightRadius=e.style.borderBottomLeftRadius=e.style.borderBottomRightRadius=2;
        }
        static Button Press(VisualElement into,string text,Action act,string id=null){
            var b=Styled(new Button(act){text=text,name=id,focusable=false});Square(b,Key);b.style.minHeight=30;b.style.marginLeft=b.style.marginTop=0;b.style.marginRight=b.style.marginBottom=6;
            b.style.paddingLeft=b.style.paddingRight=10;b.style.unityTextAlign=TextAnchor.MiddleCenter;into.Add(b);return b;
        }
        static VisualElement Box(VisualElement into,FlexDirection way=FlexDirection.Column){var e=new VisualElement();e.style.flexDirection=way;into.Add(e);return e;}
        static ScrollView Slim(ScrollView view){
            var bar=view.verticalScroller;bar.style.width=bar.style.minWidth=8;bar.style.borderLeftWidth=0;bar.lowButton.style.display=bar.highButton.style.display=DisplayStyle.None;
            var slider=bar.slider;slider.style.marginTop=slider.style.marginBottom=0;slider.style.width=slider.style.minWidth=8;
            foreach(string part in new[]{"unity-tracker","unity-dragger-border","unity-dragger"}){var e=slider.Q(part);if(e==null)continue;Square(e,part=="unity-dragger"?new Color(.34f,.33f,.3f):Color.clear);e.style.width=8;e.style.left=0;}
            return view;
        }
        static void Entry(VisualElement field){Styled(field);Square(field,Key);field.style.height=30;field.style.paddingTop=field.style.paddingBottom=0;foreach(var text in field.Query<TextElement>().ToList()){text.style.paddingTop=text.style.paddingBottom=text.style.marginTop=text.style.marginBottom=0;text.style.unityTextAlign=TextAnchor.MiddleLeft;text.style.alignSelf=Align.Stretch;}}
        static void Pad(VisualElement e,int across,int down){e.style.paddingLeft=e.style.paddingRight=across;e.style.paddingTop=e.style.paddingBottom=down;}

        internal void Build(VisualElement host){
            host.Clear();host.pickingMode=PickingMode.Ignore;tiles.Clear();tabs.Clear();images.Clear();
            root=new VisualElement{name="ship-designer"};root.StretchToParentSize();var font=Resources.Load<UnityEngine.TextCore.Text.FontAsset>("MassiveArmy/UI/Fonts/Rajdhani SDF");if(font!=null)root.style.unityFontDefinition=FontDefinition.FromSDFFont(font);root.style.backgroundColor=ShipDesignerView.Background;root.style.display=Open?DisplayStyle.Flex:DisplayStyle.None;host.Add(root);
            var bar=Box(root,FlexDirection.Row);bar.style.backgroundColor=Board;Pad(bar,14,8);bar.style.alignItems=Align.Center;bar.style.flexShrink=0;bar.style.flexWrap=Wrap.Wrap;
            title=Text(bar,"Ship designer",Ink,20);title.style.marginRight=16;
            name=new TextField{name="design-name",maxLength=ShipDesignCode.MaximumName};name.style.width=230;name.style.marginRight=8;name.style.marginBottom=6;
            var field=name.Q<VisualElement>(className:TextField.inputUssClassName);if(field!=null)Entry(field);
            name.RegisterValueChangedCallback(e=>{board?.Rename(e.newValue);replacing=null;});bar.Add(name);
            Press(bar,"Open",()=>{openList.style.display=openList.style.display==DisplayStyle.None?DisplayStyle.Flex:DisplayStyle.None;ListDesigns();},"designer-open");
            Press(bar,"Save",()=>Save(),"designer-save");
            Press(bar,"Copy code",()=>{GUIUtility.systemCopyBuffer=ShipDesignCode.Write(board.Design);Tell("Design code copied. Anyone can paste it into their designer.");},"designer-copy");
            Press(bar,"Paste code",()=>Paste(GUIUtility.systemCopyBuffer),"designer-paste");
            undo=Press(bar,"Undo",()=>Step(true),"designer-undo");redo=Press(bar,"Redo",()=>Step(false),"designer-redo");
            var gap=Box(bar);gap.style.flexGrow=1;
            var go=Press(bar,"Fly this ship",Fly,"designer-fly");go.style.backgroundColor=Amber;go.style.color=new Color(.08f,.05f,.02f);
            Press(bar,"Close",()=>Set(false),"designer-close");

            var middle=Box(root,FlexDirection.Row);middle.style.flexGrow=1;middle.style.minHeight=0;
            var left=Box(middle);left.style.width=304;left.style.flexShrink=0;left.style.backgroundColor=Board;Pad(left,12,10);left.style.marginTop=1;
            var row=Box(left,FlexDirection.Row);build=Press(row,"Build",()=>Use(Tool.Build),"tool-build");remove=Press(row,"Remove",()=>Use(Tool.Remove),"tool-remove");switcher=Press(row,"Switch",()=>Use(Tool.Switch),"tool-switch");
            foreach(var b in new[]{build,remove,switcher}){b.style.flexGrow=1;b.style.flexBasis=0;}
            row=Box(left,FlexDirection.Row);row.style.flexWrap=Wrap.Wrap;row.style.marginTop=4;
            foreach(var f in Families){string id=f;tabs[f]=Press(row,f,()=>{family=id;ListParts();Paint();},"family-"+f);}
            var scroll=Slim(new ScrollView{name="parts"});scroll.style.flexGrow=1;scroll.style.minHeight=0;scroll.horizontalScrollerVisibility=ScrollerVisibility.Hidden;left.Add(scroll);parts=scroll.contentContainer;parts.style.flexDirection=FlexDirection.Row;parts.style.flexWrap=Wrap.Wrap;

            canvas=new VisualElement{name="ship-canvas"};canvas.style.flexGrow=1;canvas.style.minWidth=0;canvas.style.overflow=Overflow.Hidden;middle.Add(canvas);
            canvas.RegisterCallback<PointerDownEvent>(e=>{Press(e.button,e.localPosition);canvas.CapturePointer(e.pointerId);e.StopPropagation();});
            canvas.RegisterCallback<PointerMoveEvent>(e=>Move(e.localPosition));
            canvas.RegisterCallback<PointerUpEvent>(e=>{canvas.ReleasePointer(e.pointerId);Release(e.button,e.localPosition);e.StopPropagation();});
            canvas.RegisterCallback<PointerLeaveEvent>(e=>{if(held<0){inside=false;reghost=true;}});
            canvas.RegisterCallback<WheelEvent>(e=>{Zoom(e.delta.y);e.StopPropagation();});
            canvas.RegisterCallback<GeometryChangedEvent>(_=>redraw=true);
            var over=Box(canvas,FlexDirection.Row);over.style.position=Position.Absolute;over.style.left=12;over.style.top=12;over.pickingMode=PickingMode.Ignore;
            deck=Press(over,"",()=>Deck(-1),"view-deck");conduits=Press(over,"Conduits",()=>{wiring=!wiring;remesh=true;Paint();},"view-conduits");autowire=Press(over,"Auto-wire",Wire,"designer-wire");warpfit=Press(over,"Fit warp ring",FitWarp,"designer-warp");liftfit=Press(over,"Fit lift jets",FitLift,"designer-lift");mirror=Press(over,"Mirror",()=>{board.symmetric=!board.symmetric;reghost=true;Paint();},"view-mirror");
            foreach(var b in new VisualElement[]{deck,conduits,autowire,warpfit,liftfit,mirror})b.RegisterCallback<PointerDownEvent>(e=>e.StopPropagation());
            var foot=Box(canvas);foot.style.position=Position.Absolute;foot.style.left=12;foot.style.right=12;foot.style.bottom=10;foot.pickingMode=PickingMode.Ignore;
            status=Text(foot,"",Ink,16);status.name="designer-status";status.style.marginBottom=6;Text(foot,Controls,Quiet,13).style.whiteSpace=WhiteSpace.Pre;

            openList=new VisualElement{name="open-list"};openList.style.position=Position.Absolute;openList.style.left=310;openList.style.top=58;openList.style.width=520;openList.style.maxHeight=Length.Percent(80);openList.style.backgroundColor=new Color(.1f,.097f,.09f);Pad(openList,14,12);openList.style.display=DisplayStyle.None;
            var right=Slim(new ScrollView());right.style.width=318;right.style.flexShrink=0;right.style.flexGrow=0;right.style.backgroundColor=Board;right.style.marginTop=1;right.horizontalScrollerVisibility=ScrollerVisibility.Hidden;middle.Add(right);stats=right.contentContainer;Pad(stats,14,12);
            root.Add(openList);ListParts();shown=-1;redraw=remesh=true;Paint();
        }

        void ListParts(){
            if(parts==null)return;parts.Clear();tiles.Clear();images.Clear();nextPicture=0;
            foreach(var spec in ShipParts.All){
                if(spec.family!=family)continue;string id=spec.id;
                var tile=Press(parts,"",()=>{Choose(id);},"part-"+id);tile.style.width=128;tile.style.flexDirection=FlexDirection.Column;Pad(tile,4,4);tile.style.whiteSpace=WhiteSpace.Normal;
                var picture=new Image{scaleMode=ScaleMode.ScaleToFit,pickingMode=PickingMode.Ignore};picture.style.height=72;picture.style.width=116;tile.Add(picture);images[id]=picture;if(pictures.TryGetValue(id,out var ready))picture.image=ready;
                var label=Text(tile,spec.title,Ink,12);label.style.unityTextAlign=TextAnchor.MiddleCenter;tiles[id]=tile;
            }
        }
        void ListDesigns(){
            openList.Clear();
            void Row(string label,Func<ShipBlueprint> make){Press(openList,label,()=>{var made=make();if(made!=null)Load(made);openList.style.display=DisplayStyle.None;},"open-"+label).style.unityTextAlign=TextAnchor.MiddleLeft;}
            Row("My ship now",current);
            Row("Starting ship",()=>ShipDesigns.Create("explorer"));
            Row("Empty board",()=>new ShipBlueprint{name="New ship"});
            var saved=Saved();
            if(saved.Count>0){
                Text(openList,"Saved designs",Quiet).style.marginTop=8;var list=Slim(new ScrollView());list.style.maxHeight=260;list.style.flexGrow=0;list.style.marginTop=6;openList.Add(list);
                foreach(var file in saved){string path=file;var row2=Box(list,FlexDirection.Row);var b=Press(row2,Path.GetFileNameWithoutExtension(file),()=>{var made=ReadFile(path);if(made!=null)Load(made);openList.style.display=DisplayStyle.None;},"saved-"+Path.GetFileNameWithoutExtension(file));b.style.unityTextAlign=TextAnchor.MiddleLeft;b.style.flexGrow=1;
                    Button delete=null;delete=Press(row2,"Delete",()=>{
                        if(delete.text=="Delete"){delete.text="Really delete?";delete.style.color=Red;return;}
                        try{File.Delete(path);}catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){Tell("The design could not be deleted",true);}ListDesigns();
                    },"delete-"+Path.GetFileNameWithoutExtension(file));
                }
            }
            Text(openList,"Generate one",Quiet).style.marginTop=8;
            var row=Box(openList,FlexDirection.Row);row.style.marginTop=6;
            DropdownField Pick(Type kind,DropdownField old){
                var names=new List<string>(Enum.GetNames(kind));var d=new DropdownField(names,old?.index>=0?old.index:0);d.style.flexGrow=1;d.style.flexBasis=0;d.style.marginLeft=0;d.style.marginRight=6;
                var face=d.Q<VisualElement>(className:DropdownField.inputUssClassName);if(face!=null)Entry(face);row.Add(d);return d;
            }
            role=Pick(typeof(ShipRole),role);size=Pick(typeof(ShipSize),size);style=Pick(typeof(ShipStyle),style);
            Press(openList,"Generate",()=>Generate((ShipRole)role.index,(ShipSize)size.index,(ShipStyle)style.index,Guid.NewGuid().GetHashCode()&int.MaxValue),"open-generate").style.marginTop=6;
        }

        // ---- Designs
        internal void Load(ShipBlueprint design){
            if(board==null)board=new ShipDesigner(design);else board.Open(design);
            top=int.MaxValue;view.Frame(board.Grid);remesh=true;name?.SetValueWithoutNotify(board.Design.name);replacing=null;Tell("");
        }
        internal void Generate(ShipRole r,ShipSize s,ShipStyle look,int seed){
            try{Load(ShipGenerator.Create(new ShipBrief(r,s,look,seed)));}catch(InvalidOperationException){Tell("That one did not work out. Press Generate again.",true);}
        }
        internal void Paste(string code){var made=ShipDesignCode.Read(code,out var error);if(made==null)Tell(error,true);else Load(made);}
        static List<string> Saved(){var list=new List<string>();if(Directory.Exists(Folder))list.AddRange(Directory.GetFiles(Folder,"*.ship"));list.Sort(StringComparer.OrdinalIgnoreCase);return list;}
        ShipBlueprint ReadFile(string path){
            try{var info=new FileInfo(path);if(info.Length>ShipDesignCode.MaximumLength+16){Tell("That design is too large",true);return null;}var made=ShipDesignCode.Read(File.ReadAllText(path),out var error);if(made==null)Tell(error,true);return made;}
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){Tell("That design could not be read",true);return null;}
        }
        static void WriteFile(string file,string code){
            Directory.CreateDirectory(Folder);string path=Path.Combine(Folder,file+".ship"),fresh=path+".new";File.WriteAllText(fresh,code);if(File.Exists(path))File.Delete(path);File.Move(fresh,path);
        }
        internal bool Save(){
            string file=ShipDesignCode.CleanName(board.Design.name);board.Rename(file);name?.SetValueWithoutNotify(file);
            string path=Path.Combine(Folder,file+".ship"),code=ShipDesignCode.Write(board.Design);
            try{
                if(File.Exists(path)&&replacing!=file&&File.ReadAllText(path)!=code){replacing=file;Tell("There is already a design called "+file+". Press Save again to replace it, or change the name.",true);return false;}
                WriteFile(file,code);replacing=file;Tell("Saved "+file);return true;
            }catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException){Tell("The design could not be saved: "+e.Message,true);return false;}
        }
        void KeepDraft(){if(board==null||board.Design.parts.Count==0||!board.CanUndo)return;try{WriteFile(Draft,ShipDesignCode.Write(board.Design));}catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){Debug.LogWarning("Ship designer draft: "+e.Message);}}
        internal void Fly(){
            var finished=board.Finished();var check=ShipDesignReview.Of(finished);
            if(!check.Ready){Tell("Not ready to fly: "+check.stops[0],true);return;}
            KeepDraft();var result=fly(ShipDesignCode.Write(finished),check.deck);
            Tell(result.error??result.done,result.error!=null);
        }
        internal void Tell(string text,bool bad=false){message=text??"";messageBad=bad;Paint();}

        // ---- Tools
        internal void Choose(string id){if(ShipParts.Find(id)==null)return;if(part!=id){part=id;chambers=0;turn=0;flip=false;}turned=false;tool=Tool.Build;if(ShipParts.Find(id).kind==ShipPartKind.Cable&&!wiring&&top==int.MaxValue)Tell("Conduits run inside rooms. Press Page Down to open a deck, or C to see the wiring.");family=ShipParts.Find(id).family;if(parts!=null&&!tiles.ContainsKey(id))ListParts();reghost=true;Paint();}
        internal void Use(Tool next){tool=next;reghost=true;Paint();}
        /// <summary>Lays the missing conduits and says how it went.</summary>
        internal void Wire(){
            if(board==null)return;var done=board.Wire();if(done.laid.Count>0)wiring=true;Changed(null);
            var field=new ShipField(board.Grid,board.Grid.Power());
            if(field.Fitted&&field.powered>0&&!field.Encloses)done.troubles.Add(field.fault+". Press E to fit a bigger ring");
            Report(done,"");
        }
        /// <summary>Fits a ring big enough for the ship and wires everything.</summary>
        internal void FitWarp(){
            if(board==null)return;var done=board.FitWarp(out int coils);Changed(null);
            Report(done,coils>0?$"Fitted {coils} coils. ":done.troubles.Count==0?"The warp bubble already holds the whole ship. ":"");
        }
        /// <summary>Hangs vertical thrusters under the hull and wires them.</summary>
        internal void FitLift(){
            if(board==null)return;board.FitLift(out int jets,out var trouble);Changed(null);
            Tell(jets>0?$"Fitted {jets} lift jets. Undo takes them back.":trouble??"This ship already climbs well.",trouble!=null);
        }
        void Report(ShipWiring done,string first){
            int n=done.laid.Count;string text=first+(n>0?$"Laid {n} conduit{(n==1?"":"s")}. Undo takes {(n==1?"it":"them")} back.":done.troubles.Count==0?"Everything is wired.":"");
            if(done.troubles.Count>0)text+=(text.Length>0?"\n":"")+string.Join("\n",done.troubles.GetRange(0,Math.Min(3,done.troubles.Count)))+(done.troubles.Count>3?$"\nand {done.troubles.Count-3} more":"");
            Tell(text,done.troubles.Count>0);
        }
        void Step(bool back){if(board==null||!(back?board.Undo():board.Redo()))return;name?.SetValueWithoutNotify(board.Design.name);Changed(null);}
        internal void Turn(int axis){turn=ShipDesigner.Turned(turn,axis);turned=true;reghost=true;}
        internal void Deck(int step){
            int low=int.MaxValue,high=int.MinValue;foreach(var p in board.Design.parts)foreach(var c in ShipGrid.Cells(p)){low=Math.Min(low,c.y);high=Math.Max(high,c.y);}
            if(low>high)low=high=0;
            // Down from the whole ship opens the top deck; past the last deck it closes again.
            if(top==int.MaxValue)top=step<0?high:low;else{top+=step;if(top>high||top<low)top=int.MaxValue;}
            remesh=true;Paint();
        }
        void Changed(string error){if(error!=null)Tell(error,true);else if(messageBad)Tell("");remesh=true;Paint();}
        static bool Cable(string id)=>ShipParts.Find(id).kind==ShipPartKind.Cable;
        Ray Aim(){var r=canvas.contentRect;return view.RayAt(new Vector2(pointer.x/Mathf.Max(1,r.width),pointer.y/Mathf.Max(1,r.height)));}

        /// <summary>Works out what the pointer is on, and what a click there would do.</summary>
        void Point(){
            hovered=null;plan=null;refusal=null;if(!inside||canvas==null)return;Target(Aim());
        }
        internal void Target(Ray ray){
            hovered=null;plan=null;refusal=null;ShipDesignerView.Hit hit;
            if(tool!=Tool.Build){
                if(wiring&&ShipDesignerView.Find(board.Grid,ray,top,true,out hit)&&hit.part!=null){hovered=hit.part;return;}
                if(ShipDesignerView.Find(board.Grid,ray,top,false,out hit))hovered=hit.part;return;
            }
            if(!ShipDesignerView.Find(board.Grid,ray,top,false,out hit))return;hovered=hit.part;GridCell at;
            if(Cable(part)&&hit.part!=null){
                // A conduit goes into the room or hull piece pointed at; against anything else it runs along the outside.
                bool host=ShipGrid.Carries(hit.part.part,part=="switch");
                if(host)at=hit.cell;else if(hit.hasOpen)at=hit.open;else return;
            }else if(hit.hasOpen)at=hit.open;else return;
            // Fittings mount against whatever is pointed at until the player turns them by hand.
            if(!turned&&hit.part!=null)turn=ShipDesigner.Mounted(part,turn,flip,hit.cell+-hit.open);
            at=board.Settle(part,at,turn,flip,chambers);plan=board.Plan(part,at,turn,flip,chambers);refusal=board.Refusal(plan);
        }
        internal void Act(){
            if(tool==Tool.Build){if(plan==null)return;if(refusal!=null){Tell(refusal,true);return;}Changed(board.Place(part,plan[0].cell,turn,flip,chambers));}
            else if(hovered==null)Tell("Point at a part",true);
            else if(tool==Tool.Remove)Changed(board.Remove(hovered.id));
            else{bool off=!hovered.off;string what=ShipParts.Find(hovered.part).title;string error=board.Toggle(hovered.id);Changed(error);if(error==null)Tell(what+(off?" switched off":" switched on"));}
        }
        /// <summary>Takes the part pointed at, with its orientation, as the one to build next.</summary>
        internal void Copy(){if(hovered==null)return;var from=hovered;Choose(from.part);turn=from.turn;flip=from.mirror;chambers=from.chambers;turned=true;reghost=true;Paint();}

        void Press(int button,Vector2 at){if(held>=0)return;held=button;pressedAt=last=at;dragged=false;openList.style.display=DisplayStyle.None;name.Blur();pointer=at;inside=true;}
        void Move(Vector2 at){
            var by=at-last;last=at;
            if(held>=0&&(at-pressedAt).magnitude>5)dragged=true;
            if(held==1&&dragged){view.yaw+=by.x*.35f;view.pitch=Mathf.Clamp(view.pitch+by.y*.3f,-85,89);redraw=true;}
            else if(held==2&&dragged){float scale=view.distance*.0011f;view.focus+=view.Facing*new Vector3(-by.x*scale,by.y*scale,0);redraw=true;}
            pointer=at;inside=true;
            if(held<=0){
                reghost=true;
                // Conduits are laid by dragging: each new cell on the way takes a piece.
                if(held==0&&dragged&&tool==Tool.Build&&Cable(part)){Point();if(plan!=null&&refusal==null)Act();}
            }
        }
        void Release(int button,Vector2 at){
            if(button!=held)return;held=-1;pointer=at;
            if(button==0&&!(dragged&&tool==Tool.Build&&Cable(part))){Point();Act();}
            reghost=true;
        }
        internal void Zoom(float by){view.distance=Mathf.Clamp(view.distance*Mathf.Pow(1.1f,Mathf.Clamp(by,-3,3)),6,260);redraw=true;reghost=true;}

        void Keys(Keyboard k){
            bool control=k.ctrlKey.isPressed;
            if(control){if(k.zKey.wasPressedThisFrame)Step(true);if(k.yKey.wasPressedThisFrame)Step(false);if(k.sKey.wasPressedThisFrame)Save();return;}
            if(k.rKey.wasPressedThisFrame)Turn(1);if(k.tKey.wasPressedThisFrame)Turn(0);if(k.gKey.wasPressedThisFrame)Turn(2);
            if(k.fKey.wasPressedThisFrame){flip=!flip;reghost=true;}
            if(k.bKey.wasPressedThisFrame)Use(Tool.Build);if(k.xKey.wasPressedThisFrame)Use(Tool.Remove);if(k.vKey.wasPressedThisFrame)Use(Tool.Switch);
            if(k.qKey.wasPressedThisFrame){Point();Copy();}
            if(k.cKey.wasPressedThisFrame){wiring=!wiring;remesh=true;Paint();}
            if(k.wKey.wasPressedThisFrame)Wire();if(k.eKey.wasPressedThisFrame)FitWarp();if(k.lKey.wasPressedThisFrame)FitLift();
            if(k.mKey.wasPressedThisFrame){board.symmetric=!board.symmetric;reghost=true;Paint();}
            if(k.pageDownKey.wasPressedThisFrame)Deck(-1);if(k.pageUpKey.wasPressedThisFrame)Deck(1);
            if(k.homeKey.wasPressedThisFrame){view.Frame(board.Grid);redraw=true;}
        }

        // ---- Showing
        void Paint(){
            if(root==null||board==null)return;
            void On(Button b,bool on){b.style.backgroundColor=on?Chosen:Key;}
            On(build,tool==Tool.Build);On(remove,tool==Tool.Remove);On(switcher,tool==Tool.Switch);On(mirror,board.symmetric);On(conduits,wiring);On(deck,top!=int.MaxValue);
            deck.text=top==int.MaxValue?"All decks":top==0?"Main deck":top>0?"Deck +"+top:"Under deck";mirror.text=board.symmetric?"Mirror on":"Mirror off";
            foreach(var t in tabs)On(t.Value,t.Key==family);foreach(var t in tiles)On(t.Value,t.Key==part&&tool==Tool.Build);
            undo.SetEnabled(board.CanUndo);redo.SetEnabled(board.CanRedo);
            status.text=refusal!=null&&!messageBad?refusal:message;status.style.color=messageBad||refusal!=null?Red:Ink;
            redraw=true;
        }
        void ShowStats(){
            stats.Clear();var d=review.deck;var power=d.power;
            // Stands out while something still needs a conduit.
            if(autowire!=null)autowire.style.color=power.unwired.Count>0?Amber:Ink;if(warpfit!=null)warpfit.style.color=d.field.Fitted&&d.field.powered>0&&!d.field.Encloses?Amber:Ink;
            void Line(string label,string value,bool bad=false){var row=Box(stats,FlexDirection.Row);row.style.justifyContent=Justify.SpaceBetween;row.style.marginBottom=4;Text(row,label,Quiet);Text(row,value,bad?Red:Ink);}
            Line("Parts",board.Design.parts.Count+" of "+ShipDesignCode.MaximumParts);Line("Weight",$"{d.mass/1000:0} t");
            Line("Power",$"{power.used:0} of {power.supply:0} kW",power.starved.Count>0);Line("Forward thrust",$"{d.ForwardThrust/1000:0} kN",d.ForwardThrust<=0);
            Line("Warp",d.field.Fitted?d.field.fault==null?"Ready":"Not working":"No ring fitted",d.field.Fitted&&d.field.fault!=null);
            if(!wiring&&top==int.MaxValue)Line("Triangles",$"{view.Triangles/1000} thousand",view.Triangles>300000);
            void Drives(){
                var spec=ShipParts.Find(part);if(spec.chambers.Length==0||tool!=Tool.Build)return;
                Text(stats,spec.title+" version",Quiet).style.marginTop=12;var row=Box(stats,FlexDirection.Row);row.style.marginTop=6;int now=chambers==0?spec.chambers[0]:chambers;
                foreach(int c in spec.chambers){int count=c;var b=Press(row,c.ToString(),()=>{chambers=count==spec.chambers[0]?0:count;reghost=true;ShowStats();},"chambers-"+c);if(c==now)b.style.backgroundColor=Chosen;}
            }
            Drives();
            void Part(){var spec=ShipParts.Find(part);if(tool!=Tool.Build)return;string about=$"{spec.title}: {spec.mass/1000:0.##} t";if(spec.supply>0)about+=$", gives {spec.supply:0} kW";if(spec.demand>0)about+=$", needs {spec.demand:0} kW";if(spec.thrust>0)about+=$", {spec.thrust/1000:0} kN";Text(stats,about,Quiet,13).style.marginTop=12;}
            Part();
            void List(string head,List<string> lines,Color tint){if(lines.Count==0)return;Text(stats,head,tint,15).style.marginTop=16;foreach(var line in lines)Text(stats,line,Ink,13).style.marginTop=6;}
            if(review.Ready)Text(stats,"Ready to fly",Amber,15).style.marginTop=16;
            List("Fix before flying",review.stops,Red);List("Good to know",review.notes,Quiet);
        }
        string shownFor;
        /// <summary>Brings the picture and panels up to date. Cheap when nothing changed.</summary>
        internal void Refresh(){
            if(!Open||board==null)return;
            if(canvas!=null&&canvas.panel!=null&&canvas.contentRect.width>1){
                float scale=ui!=null&&root.panel.visualTree.worldBound.width>1?Screen.width/root.panel.visualTree.worldBound.width:1;
                if(view.Resize(Mathf.RoundToInt(canvas.contentRect.width*scale),Mathf.RoundToInt(canvas.contentRect.height*scale))){canvas.style.backgroundImage=Background.FromRenderTexture(view.Target);redraw=true;}
            }
            if(remesh){remesh=false;view.Show(board.Grid,top,wiring);reghost=redraw=true;}
            string want=board.Revision+"/"+part+"/"+tool+"/"+wiring+"/"+top;
            if(shown!=board.Revision||review==null){shown=board.Revision;review=ShipDesignReview.Of(board.Design,true);}
            if(stats!=null&&want!=shownFor){shownFor=want;ShowStats();}
            if(reghost){
                reghost=false;Point();view.Ghost(held==1||held==2?null:plan,refusal==null);view.ClearOutlines();
                if(tool!=Tool.Build&&hovered!=null)foreach(var p in Both(hovered))view.Outline(p,tool==Tool.Remove?Red:Amber);
                if(wiring)foreach(var p in board.Design.parts){if(board.Grid.Part(p.id)!=p||!ShipParts.Find(p.part).Device||p.cell.y>top)continue;bool live=review.deck.power.powered.Contains(p.id)||review.deck.power.live.Contains(p.id);view.Outline(p,live?new Color(1,.62f,.22f,.16f):new Color(1,.2f,.12f,.95f));}
                Paint();
            }
            if(redraw&&view.Target!=null){redraw=false;view.Render(top==int.MaxValue?0:top);canvas.MarkDirtyRepaint();}
            // One picture a frame, so opening the list never stalls.
            int n=0;foreach(var pair in images){if(n++<nextPicture)continue;nextPicture=n;if(pair.Value.image==null){if(!pictures.TryGetValue(pair.Key,out var made))pictures[pair.Key]=made=ShipDesignerView.Picture(pair.Key,232,144);pair.Value.image=made;break;}}
        }
        IEnumerable<ShipPart> Both(ShipPart p)=>board.WithTwin(p);

        internal void Set(bool value){
            if(Open==value)return;Open=value;active=value?this:null;if(!value)closedFrame=Time.frameCount;
            if(value){if(board==null){var mine=current();Load(mine??ShipDesigns.Create("explorer"));}remesh=true;held=-1;inside=false;}
            else{KeepDraft();name?.Blur();}
            if(root!=null)root.style.display=value?DisplayStyle.Flex:DisplayStyle.None;opened?.Invoke(value);Paint();
        }
        /// <summary>Runs once a frame. Returns true while the designer owns the keyboard and mouse.</summary>
        internal bool Tick(bool mayOpen){
            ui?.Tick();var k=Keyboard.current;
            if(k!=null&&Application.isFocused&&!SurvivalConsole.CapturesInput){
                bool typing=ui?.TextFocused==true;
                if(k.f6Key.wasPressedThisFrame){if(Open)Set(false);else if(mayOpen)Set(true);}
                else if(Open&&k.escapeKey.wasPressedThisFrame){if(typing)name.Blur();else if(openList!=null&&openList.style.display==DisplayStyle.Flex)openList.style.display=DisplayStyle.None;else Set(false);}
                else if(Open&&!typing)Keys(k);
            }
            Refresh();return Open;
        }
        public void Dispose(){if(active==this){active=null;KeepDraft();}ui?.Dispose();view.Dispose();foreach(var p in pictures.Values)ArmyLifetime.Destroy(p);pictures.Clear();}
    }
}
