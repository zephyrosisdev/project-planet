using System;
using System.Linq;
using MassiveArmy.Planetary;
using UnityEditor;
using UnityEngine;

namespace MassiveArmy.EditorTools
{
    public sealed class SettlementBuildingDesignerWindow : EditorWindow
    {
        const string PreviewShaderPath = "Assets/MassiveArmy/Editor/SettlementBuildingPreview.shader";
        static readonly Vector2 StreetView = new Vector2(155,32);
        [SerializeField] SettlementBuildingDesign source;
        [SerializeField] SettlementBuildingDesign draft;
        [SerializeField] int seed = 73129;
        [SerializeField] SettlementGenerationLocks generationLocks;
        [SerializeField] int randomPool;
        [SerializeField] SettlementModuleKind newModule;
        [SerializeField] Vector2 angles = StreetView;
        [SerializeField] float zoom = 1;
        SerializedObject fields;
        PreviewRenderUtility preview;
        Material material;
        Mesh mesh;
        Vector2 scroll;
        bool modified;
        string status;
        static readonly SettlementBuildingUse[] Types=(SettlementBuildingUse[])Enum.GetValues(typeof(SettlementBuildingUse));
        static readonly SettlementModuleKind[] ModuleTypes=(SettlementModuleKind[])Enum.GetValues(typeof(SettlementModuleKind));
        static readonly string[] Pools=new[]{"All building types"}.Concat(Enum.GetNames(typeof(SettlementBuildingGroup))).ToArray();

        [MenuItem("Tools/Project Planet/Settlement Building Designer")]
        public static void Open()
        {
            var window = GetWindow<SettlementBuildingDesignerWindow>("Settlement Building Designer");
            window.minSize = new Vector2(790, 500);
            window.Show();
        }

        void OnEnable()
        {
            if (draft == null) LoadDraft(source);
            else RefreshDraft();
            Undo.undoRedoPerformed += OnUndo;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo;
            preview?.Cleanup();
            preview = null;
            if (material != null) DestroyImmediate(material);
            if (mesh != null) DestroyImmediate(mesh);
        }

        void OnDestroy()
        {
            if (draft != null) DestroyImmediate(draft);
        }

        void OnUndo()
        {
            if (draft == null) return;
            modified = true;
            InvalidatePreview();
        }

        bool ReplaceDraft() => !modified || EditorUtility.DisplayDialog(
            "Discard unsaved edits?", "Save the current design first to keep your edits.", "Discard edits", "Keep editing");

        void LoadDraft(SettlementBuildingDesign design)
        {
            if (draft != null) DestroyImmediate(draft);
            source = design;
            draft = design != null ? Instantiate(design) : CreateInstance<SettlementBuildingDesign>();
            draft.name = design != null ? design.name : "New settlement building";
            draft.hideFlags = HideFlags.HideAndDontSave;
            if(design!=null)seed=design.seed;
            modified = false;
            status = null;
            RefreshDraft();
        }

        void RefreshDraft()
        {
            fields = new SerializedObject(draft);
            InvalidatePreview();
        }

        void InvalidatePreview()
        {
            if (mesh != null) DestroyImmediate(mesh);
            mesh = null;
            Repaint();
        }

        void Generate(bool randomType=false)
        {
            Undo.RecordObject(draft, "Generate settlement building");
            var use=draft.use;
            if(randomType)
            {
                var pool=Types.Where(type=>randomPool==0||(int)SettlementBuildingCatalog.GroupOf(type)==randomPool-1).ToArray();
                use=pool[new System.Random(seed).Next(pool.Length)];
            }
            draft.Generate(use,seed,generationLocks);
            fields.Update();
            modified = true;
            status = "Generated seed " + seed;
            InvalidatePreview();
        }

        void SelectType(Rect button)
        {
            var menu=new GenericMenu();
            foreach(var type in Types)
            {
                string name=SettlementBuildingCatalog.GroupOf(type)+"/"+ObjectNames.NicifyVariableName(type.ToString());
                menu.AddItem(new GUIContent(name),type==draft.use,()=>
                {
                    Undo.RecordObject(draft,"Change building type");
                    draft.use=type;
                    fields.Update();
                    modified=true;
                    InvalidatePreview();
                });
            }
            menu.DropDown(button);
        }

        void SelectModule(Rect button)
        {
            var menu=new GenericMenu();
            var district=SettlementBuildingCatalog.GroupOf(draft.use);
            foreach(var kind in ModuleTypes)
                if(SettlementBuildingDesign.ModuleGroup(kind)==district)
                    Add(kind,"Recommended/");
            foreach(var kind in ModuleTypes)
            {
                var group=SettlementBuildingDesign.ModuleGroup(kind);
                Add(kind,group.HasValue?group.Value.ToString()+"/":"Shared/");
            }
            menu.DropDown(button);

            void Add(SettlementModuleKind kind,string path)
            {
                menu.AddItem(new GUIContent(path+ObjectNames.NicifyVariableName(kind.ToString())),kind==newModule,()=>
                {
                    newModule=kind;
                    Repaint();
                });
            }
        }

        void ExportMesh()
        {
            if(draft.modules.Any(module=>module.kind==SettlementModuleKind.CustomMesh&&
                (module.mesh==null||!module.mesh.isReadable)))
            {
                status="Assign a readable mesh to each Custom Mesh module before exporting.";
                return;
            }
            string path=EditorUtility.SaveFilePanelInProject("Export building mesh",
                ObjectNames.NicifyVariableName(draft.use.ToString())+" Mesh","asset","Choose where to save the generated mesh.");
            if(string.IsNullOrEmpty(path))return;
            var exported=draft.BuildPreviewMesh();
            exported.name=System.IO.Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(exported,path);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(exported);
            status="Exported "+exported.name;
        }

        void Save(bool saveAs)
        {
            if (source == null || saveAs)
            {
                string path = EditorUtility.SaveFilePanelInProject("Save settlement building design",
                    source != null ? source.name : ObjectNames.NicifyVariableName(draft.use.ToString()), "asset",
                    "Choose where to save the editable design.");
                if (string.IsNullOrEmpty(path)) return;
                var copy = Instantiate(draft);
                copy.hideFlags = HideFlags.None;
                copy.name = System.IO.Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(copy, path);
                source = copy;
            }
            else
            {
                Undo.RecordObject(source, "Save settlement building design");
                string assetName = source.name;
                EditorUtility.CopySerialized(draft, source);
                source.name = assetName;
                source.hideFlags = HideFlags.None;
                EditorUtility.SetDirty(source);
            }
            AssetDatabase.SaveAssets();
            modified = false;
            status = "Saved " + source.name;
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("New Design", EditorStyles.toolbarButton) && ReplaceDraft()) LoadDraft(null);
                EditorGUI.BeginChangeCheck();
                var selected = (SettlementBuildingDesign)EditorGUILayout.ObjectField(source, typeof(SettlementBuildingDesign), false);
                if (EditorGUI.EndChangeCheck() && ReplaceDraft()) LoadDraft(selected);
                if (GUILayout.Button("Save", EditorStyles.toolbarButton)) Save(false);
                if (GUILayout.Button("Save As…", EditorStyles.toolbarButton)) Save(true);
                if (GUILayout.Button("Export Mesh…", EditorStyles.toolbarButton)) ExportMesh();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (var pane = new EditorGUILayout.ScrollViewScope(scroll, GUILayout.Width(335)))
                {
                    scroll = pane.scrollPosition;
                    DrawFields();
                }
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawPreview(GUILayoutUtility.GetRect(390, 320, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)));
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Drag to orbit · Scroll to zoom", EditorStyles.miniLabel);
                        if (GUILayout.Button("Reset View", GUILayout.Width(90)))
                        {
                            angles = StreetView;
                            zoom = 1;
                        }
                    }
                }
            }
        }

        void DrawFields()
        {
            fields.Update();
            EditorGUILayout.LabelField("Building", EditorStyles.boldLabel);
            Rect typeButton=EditorGUILayout.GetControlRect();
            typeButton=EditorGUI.PrefixLabel(typeButton,new GUIContent("Building type"));
            if(EditorGUI.DropdownButton(typeButton,new GUIContent(ObjectNames.NicifyVariableName(draft.use.ToString())),FocusType.Keyboard))
                SelectType(typeButton);
            randomPool=EditorGUILayout.Popup("Random type pool",randomPool,Pools);
            generationLocks=(SettlementGenerationLocks)EditorGUILayout.EnumFlagsField("Keep on generation",generationLocks);
            using (new EditorGUILayout.HorizontalScope())
            {
                seed = EditorGUILayout.IntField(seed, GUILayout.Width(95));
                if (GUILayout.Button("Generate"))
                {
                    fields.ApplyModifiedProperties();
                    Generate();
                }
                if (GUILayout.Button("Reroll"))
                {
                    fields.ApplyModifiedProperties();
                    seed = Guid.NewGuid().GetHashCode();
                    Generate();
                }
            }
            if(GUILayout.Button("Roll Random Building Type"))
            {
                fields.ApplyModifiedProperties();
                seed=Guid.NewGuid().GetHashCode();
                Generate(true);
            }
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Layout", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(fields.FindProperty("footprint"));
            int minimum=SettlementBuildingDesign.MinimumFootprintSize(draft.footprint);
            EditorGUILayout.IntSlider(fields.FindProperty("width"), minimum, 12, new GUIContent("Width (3 m cells)"));
            EditorGUILayout.IntSlider(fields.FindProperty("depth"), minimum, 12, new GUIContent("Depth (3 m cells)"));
            EditorGUILayout.PropertyField(fields.FindProperty("upperStorey"));
            if(draft.upperStorey&&!draft.PreviewHasUpperStorey)
                EditorGUILayout.HelpBox("Increase the size or change the footprint to fit a stair and landing.",MessageType.Info);
            EditorGUILayout.PropertyField(fields.FindProperty("roof"));
            if(draft.roof!=SettlementRoof.ByBuildingType&&draft.roof!=SettlementRoof.Flat)
                EditorGUILayout.PropertyField(fields.FindProperty("roofPitch"));
            EditorGUILayout.PropertyField(fields.FindProperty("yard"));
            EditorGUILayout.PropertyField(fields.FindProperty("style"));
            EditorGUILayout.PropertyField(fields.FindProperty("residentialFinish"), new GUIContent("Finish"));
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Add-on Modules", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(fields.FindProperty("automaticFacade"),new GUIContent("Standard façade details"));
            EditorGUILayout.HelpBox("Positions are in metres. Y = 3 is ground level and +Z faces the street.", MessageType.None);
            var modules = fields.FindProperty("modules");
            for (int i = 0; i < modules.arraySize; i++)
            {
                var item = modules.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var kind = item.FindPropertyRelative("kind");
                    item.isExpanded = EditorGUILayout.Foldout(item.isExpanded, kind.enumDisplayNames[kind.enumValueIndex], true);
                    if (GUILayout.Button("Remove", GUILayout.Width(65)))
                    {
                        modules.DeleteArrayElementAtIndex(i);
                        break;
                    }
                }
                if (!item.isExpanded) continue;
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("kind"));
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("position"));
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("size"));
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("yaw"));
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("colour"));
                    if((SettlementModuleKind)item.FindPropertyRelative("kind").intValue==SettlementModuleKind.CustomMesh)
                    {
                        var meshField=item.FindPropertyRelative("mesh");
                        EditorGUILayout.PropertyField(meshField);
                        if(meshField.objectReferenceValue is not Mesh custom||!custom.isReadable)
                            EditorGUILayout.HelpBox("Select a Mesh with Read/Write enabled in its import settings.",MessageType.Warning);
                    }
                }
            }
            Rect modulePicker=EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(),new GUIContent("Module to add"));
            if(EditorGUI.DropdownButton(modulePicker,new GUIContent(ObjectNames.NicifyVariableName(newModule.ToString())),FocusType.Keyboard))
                SelectModule(modulePicker);
            if (GUILayout.Button("Add Module"))
            {
                fields.ApplyModifiedProperties();
                var placed=draft.NewModule(newModule);
                var item = modules.GetArrayElementAtIndex(modules.arraySize++);
                item.FindPropertyRelative("kind").intValue = (int)placed.kind;
                item.FindPropertyRelative("position").vector3Value = placed.position;
                item.FindPropertyRelative("size").vector3Value = placed.size;
                item.FindPropertyRelative("yaw").floatValue = placed.yaw;
                item.FindPropertyRelative("colour").colorValue = placed.colour;
                item.FindPropertyRelative("mesh").objectReferenceValue = null;
                item.isExpanded = true;
            }
            if (fields.ApplyModifiedProperties())
            {
                modified = true;
                InvalidatePreview();
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.LabelField(status, EditorStyles.wordWrappedMiniLabel);
        }

        void DrawPreview(Rect rect)
        {
            var evt = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive, rect);
            if (evt.type == EventType.MouseDown && evt.button == 0 && rect.Contains(evt.mousePosition))
            {
                GUIUtility.hotControl = control;
                evt.Use();
            }
            if (GUIUtility.hotControl == control && evt.type == EventType.MouseDrag)
            {
                angles.x += evt.delta.x * .6f;
                angles.y = Mathf.Clamp(angles.y - evt.delta.y * .5f, 5, 88);
                evt.Use();
            }
            if (GUIUtility.hotControl == control && evt.type == EventType.MouseUp)
            {
                GUIUtility.hotControl = 0;
                evt.Use();
            }
            if (evt.type == EventType.ScrollWheel && rect.Contains(evt.mousePosition))
            {
                zoom = Mathf.Clamp(zoom * Mathf.Pow(1.06f, evt.delta.y), .45f, 2.5f);
                evt.Use();
            }
            if (evt.type != EventType.Repaint) return;
            mesh ??= draft.BuildPreviewMesh();
            if (preview == null)
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(PreviewShaderPath);
                if (shader == null) return;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                preview = new PreviewRenderUtility();
                preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = new Color(.155f, .177f, .206f);
                preview.camera.fieldOfView = 32;
            }
            Quaternion rotation = Quaternion.Euler(angles.y, angles.x, 0);
            float radius = Mathf.Max(1, mesh.bounds.extents.magnitude);
            preview.camera.transform.SetPositionAndRotation(mesh.bounds.center - rotation * Vector3.forward * (radius * 3.65f * zoom), rotation);
            preview.camera.nearClipPlane = Mathf.Max(.05f, radius * .018f);
            preview.camera.farClipPlane = radius * 16;
            preview.BeginPreview(rect, GUIStyle.none);
            preview.DrawMesh(mesh, Matrix4x4.identity, material, 0);
            preview.Render(false);
            var texture = preview.EndPreview();
            GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, false);
        }
    }
}
