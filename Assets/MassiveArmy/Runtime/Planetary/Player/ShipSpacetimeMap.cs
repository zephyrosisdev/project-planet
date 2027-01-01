using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Networking;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    /// <summary>The port console's map: the endless chain of universes joined by a spinning black hole, drawn as physicists draw
    /// it, with time running up. Each diamond is a whole region; the traveller's path climbs it one crossing at a time.</summary>
    public sealed partial class PlanetSpacecraft
    {
        static readonly Color MapPast = new Color(1.1f, .12f, .75f), MapAhead = new Color(.16f, .95f, .88f), MapHere = new Color(.55f, .72f, 1.1f);
        readonly List<(string name, string universe, bool aboard)> companions = new List<(string, string, bool)>();
#if UNITY_EDITOR
        internal string reviewWorldline;
#endif
        /// <summary>The address of whoever is looking at this screen.</summary>
        internal string TravellerWorldline
        {
            get
            {
#if UNITY_EDITOR
                if (reviewWorldline != null) return reviewWorldline;
#endif
                if (world == null) return "";
                return (world.NetworkPresentation ? SurvivalNetworkSession.Active?.Latest?.vitals?.worldline : world.IndustrialAuthority?.World?.worldline) ?? "";
            }
        }
        void ReadCompanions()
        {
#if UNITY_EDITOR
            if (reviewWorldline != null) return;
#endif
            companions.Clear();
            if (world != null && world.NetworkPresentation && assembly != null) SurvivalNetworkSession.Active?.Companions(assembly.id, companions);
        }

        /// <summary>Middle of a region on the map, where a diamond is two units across and a crossing climbs four.</summary>
        static Vector2 MapPlace(char region, int level) => region == Worldline.Universe ? new Vector2(1, level * 4) : region == Worldline.Parallel ? new Vector2(-1, level * 4)
            : region == Worldline.Antiverse ? new Vector2(-1, level * 4 - 2) : new Vector2(1, level * 4 - 2);

        void SpacetimeMap(Panel p)
        {
            string line = TravellerWorldline; int level = Worldline.Crossings(line); char region = Worldline.Region(line);
            const float unit = .128f, half = .3f;
            float middle = -p.width / 2 + unit * 2 + .03f; var here = MapPlace(region, level);
            Vector2 At(Vector2 v) => new Vector2(middle + v.x * unit, (v.y - here.y) * unit);
            // Lines stop at the edge of the glass.
            void Line(Vector2 a, Vector2 b, float width, Color colour, float lift = .014f)
            {
                a = At(a); b = At(b); if (a.y > b.y) (a, b) = (b, a);
                if (b.y < -half || a.y > half) return;
                if (a.y < -half) a = Vector2.Lerp(a, b, (-half - a.y) / (b.y - a.y));
                if (b.y > half) b = Vector2.Lerp(a, b, (half - a.y) / (b.y - a.y));
                Stroke(p, a, b, width, colour, lift);
            }
            Color Era(float y) => y < here.y ? Color.Lerp(MapHere, MapPast, (here.y - y) / 2.4f) : Color.Lerp(MapHere, MapAhead, (y - here.y) / 2.4f);
            void Diamond(Vector2 c, string name, bool mine)
            {
                if (Mathf.Abs(c.y - here.y) > half / unit + 1) return;
                var edge = Era(c.y); var faint = edge * .2f; if (mine) edge = Ink;
                Vector2 n = c + Vector2.up, s = c + Vector2.down, e = c + Vector2.right, w = c + Vector2.left;
                foreach (var (a, b) in new[] { (n, e), (e, s), (s, w), (w, n) }) Line(a, b, mine ? .0042f : .0026f, edge, mine ? .016f : .014f);
                // Lines of equal distance and equal time, which all gather at the corners.
                foreach (float k in new[] { -.55f, 0, .55f }) for (int i = 0; i < 8; i++)
                {
                    float a = i / 4f - 1, b = a + .25f, x = k * Mathf.Cos(a * Mathf.PI / 2), y = k * Mathf.Cos(b * Mathf.PI / 2);
                    Line(c + new Vector2(x, a), c + new Vector2(y, b), .0012f, faint, .0125f); Line(c + new Vector2(a, x), c + new Vector2(b, y), .0012f, faint, .0125f);
                }
                var at = At(c); if (Mathf.Abs(at.y) > half - .02f) return;
                var words = name.Split(' ');
                for (int i = 0; i < words.Length; i++) Label(p, at.x, at.y + .012f + ((words.Length - 1) * .5f - i) * .026f, words[i], .0175f, mine ? Ink : edge);
            }
            int low = Mathf.Max(0, level - 2);
            for (int n = low; n <= level + 2; n++)
            {
                float y = n * 4;
                Diamond(new Vector2(1, y), "UNIVERSE " + n, region == Worldline.Universe && n == level); Diamond(new Vector2(-1, y), "PARALLEL " + n, region == Worldline.Parallel && n == level);
                Diamond(new Vector2(0, y + 1), "BLACK HOLE", false);
                Diamond(new Vector2(-1, y + 2), "ANTIVERSE " + (n + 1), region == Worldline.Antiverse && n + 1 == level); Diamond(new Vector2(1, y + 2), "PARALLEL ANTI " + (n + 1), region == Worldline.ParallelAntiverse && n + 1 == level);
                Diamond(new Vector2(0, y + 3), "WHITE HOLE", false);
                // The ring at the heart of the hole, which a ship passes through or past.
                foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 16; i++)
                {
                    if (i == 7 || i == 8) continue; // room for the name
                    Line(new Vector2(side + (i % 2 == 0 ? -.05f : .05f), y + 1 + i / 8f), new Vector2(side + (i % 2 == 0 ? .05f : -.05f), y + 1 + (i + 1) / 8f), .0022f, ScreenAmber, .015f);
                }
            }
            // The way this traveller came.
            var path = new List<Vector2>();
            for (int n = Mathf.Max(0, level - 2); n <= level; n++)
            {
                char stop = n == 0 ? Worldline.Universe : line[n - 1];
                if (path.Count > 0)
                {
                    float y = (n - 1) * 4; path.Add(new Vector2(0, y + 1));
                    if (stop == Worldline.Universe || stop == Worldline.Parallel) { path.Add(new Vector2(stop == Worldline.Universe ? .42f : -.42f, y + 2)); path.Add(new Vector2(0, y + 3)); }
                }
                path.Add(MapPlace(stop, n) + Vector2.down * .46f);
            }
            for (int i = 0; i + 1 < path.Count; i++)
            {
                Vector2 a = path[Mathf.Max(0, i - 1)], b = path[i], c = path[i + 1], d = path[Mathf.Min(path.Count - 1, i + 2)]; var last = b;
                for (int s = 1; s <= 6; s++)
                {
                    float t = s / 6f; var next = .5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
                    Line(last, next, .0055f, ScreenGreen, .019f); last = next;
                }
            }
            var mark = At(path[path.Count - 1]); Ring(p, mark.x, mark.y, .011f, 0, 360, .005f, ScreenGreen, 14); Box(p, mark.x, mark.y, .008f, .008f, Ink, .021f);

            float left = middle + unit * 2 + .035f, right = p.width / 2 - .035f, row = p.height / 2 - .045f;
            void Entry(string title, string value, Color colour) { Label(p, left, row, title, .019f, ScreenAmber, -1); Label(p, right, row, value, .023f, colour, 1); row -= .038f; }
            Label(p, left, row, "SPACETIME MAP", .03f, ScreenAmber, -1); row -= .062f;
            foreach (var word in Worldline.Name(region).Split(' ')) { Label(p, left, row, word, .03f, Ink, -1); row -= .045f; }
            Label(p, left, row - .008f, Worldline.Code(line), .044f, ScreenGreen, -1); row -= .07f;
            Entry("HOLES CROSSED", level.ToString(), Ink);
            if (level > 0) Entry("CAME FROM", Worldline.Code(line.Substring(0, level - 1)), MapPast);
            if (NearHole(60, out var hole, out var radial) && OnSafePath(hole, radial))
            {
                char next = Worldline.Leads(hole.OffAxis(radial), Vector3.Dot(radial.Float, hole.SpinAxis) >= 0);
                Entry("COURSE TO", Worldline.Code(next, level + 1), MapAhead);
            }
            foreach (var other in companions)
            {
                if (row < -p.height / 2 + .025f) break;
                string name = Plain(other.name); while (name.Length > 1 && ShipLettering.Measure(name, .02f) > right - left - .09f) name = name.Substring(0, name.Length - 1);
                Label(p, left, row, name, .019f, other.aboard ? ScreenGreen : ScreenRule, -1); Label(p, right, row, other.universe ?? "", .02f, Ink, 1); row -= .033f;
            }
        }
    }
}
