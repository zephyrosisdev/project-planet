using UnityEngine;
using UnityEngine.UIElements;

namespace MassiveArmy.Planetary
{
    internal sealed class BlueprintWheel : System.IDisposable
    {
        internal static int Start(int page) => page == 0 ? 0 : page == 1 ? 10 : 15;
        internal static int Count(int page) => page == 0 ? 10 : page == 1 ? 5 : 11;
        internal static int Page(int index) => index < 10 ? 0 : index < 15 ? 1 : 2;

        readonly RtsUiController ui;
        readonly PlayerModuleProfile[] profiles;
        readonly Label[] labels = new Label[11];
        VisualElement panel;
        Label title;
        int page, selected;
        bool open;

        internal BlueprintWheel(Transform parent, PlayerModuleProfile[] profiles)
        {
            this.profiles = profiles;
            ui = new RtsUiController(parent, Build, Refresh, () => false);
            ui.SetSortOrder(42);
            ui.Attach();
        }

        void Build(VisualElement root)
        {
            root.Clear();
            root.pickingMode = PickingMode.Ignore;
            panel = new VisualElement { pickingMode = PickingMode.Ignore };
            panel.StretchToParentSize();
            root.Add(panel);
            title = LabelAt(50, 50, 260, 72);
            for (int n = 0; n < labels.Length; n++)
                labels[n] = LabelAt(50, 50, 114, 50);
            Refresh();
        }

        Label LabelAt(float x, float y, int width, int height)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.left = Length.Percent(x);
            label.style.top = Length.Percent(y);
            label.style.marginLeft = -width / 2;
            label.style.marginTop = -height / 2;
            label.style.width = width;
            label.style.height = height;
            label.style.backgroundColor = new Color(.025f, .055f, .085f, .96f);
            label.style.color = Color.white;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(label);
            return label;
        }

        void Refresh()
        {
            if (panel == null) return;
            panel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (!open) return;

            int count = Count(page);
            string heading = page == 0 ? "Structures" : page == 1 ? "Floors and stairs" : "Rooms";
            title.text = heading + "\nScroll: category · Release RMB: select";
            for (int n = 0; n < labels.Length; n++)
            {
                var label = labels[n];
                label.style.display = n < count ? DisplayStyle.Flex : DisplayStyle.None;
                if (n >= count) continue;
                float angle = n * Mathf.PI * 2 / count;
                int index = Start(page) + n;
                label.style.left = Length.Percent(50 + Mathf.Cos(angle) * 27);
                label.style.top = Length.Percent(50 - Mathf.Sin(angle) * 32);
                label.text = profiles[index].name;
                label.style.color = index == selected ? new Color(.2f, 1, .65f) : Color.white;
            }
        }

        internal void Show(int category, int selection)
        {
            if (open && page == category && selected == selection) return;
            page = category;
            selected = selection;
            open = true;
            ui.Tick();
        }

        internal void Hide()
        {
            if (!open) return;
            open = false;
            Refresh();
        }

        public void Dispose() => ui.Dispose();
    }
}
