using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // Two pictures to choose how the sides of the cord move.
    public sealed partial class NecklaceFitterWindow
    {
        static Color BoneColor => Tone(0x4ca0ff, 0x1464d2);
        static Color PendantBoneColor => Tone(0xebb93c, 0xbe870a);
        static Color CordColor => Tone(0xa0a0a0, 0x5a5a5a);

        // Known after the first frame.
        float sidesWidth;

        /// <summary>Returns true when the user picked the other one.</summary>
        /// <param name="still">Why this changes nothing now, or null.</param>
        /// <param name="moves">What moves all the same, or null.</param>
        bool PickSides(ref bool loose, bool hasPendant, string still, string moves)
        {
            using var disabled = new EditorGUI.DisabledScope(still != null);
            const float picture = 118, between = 8;
            GUILayout.Label("How the sides of the cord move");
            GUIStyle name = Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 0, true, TextAnchor.UpperCenter), note = Letters(EditorStyles.label, MutedColor, 11, false, TextAnchor.UpperCenter);
            var choices = new[]
            {
                (loose: false, name: new GUIContent("With the front"), note: new GUIContent("Fewer bones"), tip: "The whole front of the cord moves together."),
                (loose: true, name: new GUIContent("Also on their own"), note: new GUIContent("More bones"), tip: "The left and right side also move by themselves. This adds two moving bones and a helper.")
            };
            float NameWidth(GUIContent text)
            {
                name.CalcMinMaxWidth(text, out _, out float wide);
                return wide;
            }
            // Below each other when the text does not fit.
            bool stacked = sidesWidth > 0 && choices.Max(choice => NameWidth(choice.name)) + 12 > (sidesWidth - between) / 2;
            float line = name.lineHeight + 2, height = picture + line + note.lineHeight + 12;
            var area = GUILayoutUtility.GetRect(0, stacked ? height * 2 + between : height, GUILayout.ExpandWidth(true));
            GUILayout.Space(6);
            if (Event.current.type == EventType.Repaint && sidesWidth != area.width)
            {
                sidesWidth = area.width;
                Repaint();
            }
            bool picked = false;
            for (int i = 0; i < choices.Length; i++)
            {
                var choice = choices[i];
                float width = stacked ? area.width : (area.width - between) / 2;
                var rect = stacked ? new Rect(area.x, area.y + i * (height + between), width, height) : new Rect(area.x + i * (width + between), area.y, width, height);
                bool chosen = loose == choice.loose;
                Hand(rect);
                if (Event.current.type == EventType.Repaint)
                {
                    Fill(rect, GUI.enabled && rect.Contains(Event.current.mousePosition) && !chosen ? BarColor : Tone(0x464646, 0xdedede), 5);
                    Edge(rect, chosen ? BoneColor : EdgeColor, chosen ? 2 : 1, 5);
                    DrawBones(new Vector2(rect.center.x, rect.y), choice.loose, hasPendant);
                    if (chosen) DrawCheck(new Vector2(rect.xMax - 15, rect.y + 15));
                    name.Draw(new Rect(rect.x, rect.y + picture, width, line), choice.name, false, false, false, false);
                    note.Draw(new Rect(rect.x, rect.y + picture + line, width, note.lineHeight + 4), choice.note, false, false, false, false);
                }
                if (!GUI.Button(rect, new GUIContent("", choice.tip), GUIStyle.none) || chosen) continue;
                loose = choice.loose;
                picked = true;
            }
            if (still != null) DrawReason(area, still, moves);
            return picked;
        }

        /// <summary>On top of the pictures, so that nobody has to search for it and nothing below moves.</summary>
        static void DrawReason(Rect area, string still, string moves)
        {
            if (Event.current.type != EventType.Repaint) return;
            const float pad = 10;
            GUIStyle reason = Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 0, true, TextAnchor.UpperCenter), rest = Letters(EditorStyles.label, MutedColor, 11, false, TextAnchor.UpperCenter);
            float width = Mathf.Min(area.width - 24, 290), inner = width - pad * 2;
            float first = reason.CalcHeight(new GUIContent(still), inner), second = moves == null ? 0 : rest.CalcHeight(new GUIContent(moves), inner);
            var box = new Rect(area.center.x - width / 2, area.center.y - (first + second) / 2 - pad, width, first + second + pad * 2);
            bool enabled = GUI.enabled;
            GUI.enabled = true;
            Fill(box, BoxColor, 5);
            Edge(box, EdgeColor, 1, 5);
            reason.Draw(new Rect(box.x + pad, box.y + pad, inner, first), still, false, false, false, false);
            if (moves != null) rest.Draw(new Rect(box.x + pad, box.y + pad + first, inner, second), moves, false, false, false, false);
            GUI.enabled = enabled;
        }

        /// <summary>The cord from the front, with the bones that move it.</summary>
        static void DrawBones(Vector2 top, bool loose, bool hasPendant)
        {
            Vector2 left = new(-52, 20), right = new(52, 20), start = new(0, 20), middle = new(0, 52), front = new(0, 86);
            Vector2 sideStart = new(-22, 76), sideEnd = new(-50, 48);
            Line(left, right, new Vector2(-46, 4), new Vector2(46, 4), 2);
            Line(left, front, sideEnd, sideStart, 4);
            Line(right, front, Mirror(sideEnd), Mirror(sideStart), 4);
            if (loose)
            {
                var side = Handles.MakeBezierPoints(left, front, sideEnd, sideStart, 41)[17];
                Bone(middle, side, BoneColor);
                Bone(middle, Mirror(side), BoneColor);
            }
            Bone(start, middle, BoneColor);
            Bone(middle, front, BoneColor);
            if (hasPendant) Bone(front, new Vector2(0, 110), PendantBoneColor);

            static Vector2 Mirror(Vector2 point) => new(-point.x, point.y);

            void Line(Vector2 from, Vector2 to, Vector2 fromBend, Vector2 toBend, float width) =>
                Handles.DrawBezier(top + from, top + to, top + fromBend, top + toBend, Faded(CordColor), null, width);

            void Bone(Vector2 from, Vector2 to, Color color)
            {
                var along = to - from;
                var wide = top + from + along * .22f;
                var beside = new Vector2(-along.y, along.x).normalized * Mathf.Min(5.5f, along.magnitude * .16f);
                Handles.color = Faded(color);
                Handles.DrawAAConvexPolygon(top + from, wide + beside, top + to, wide - beside);
                Handles.color = Color.white;
                Dot(top + from, 2.6f, color);
                Dot(top + to, 2.6f, color);
            }
        }

        static void DrawCheck(Vector2 center)
        {
            Dot(center, 7.5f, BoneColor);
            Handles.color = Faded(Color.white);
            Handles.DrawAAPolyLine(3, center + new Vector2(-4, 0), center + new Vector2(-1, 3), center + new Vector2(4, -3));
            Handles.color = Color.white;
        }

        static void Dot(Vector2 center, float radius, Color color) => Fill(new Rect(center.x - radius, center.y - radius, radius * 2, radius * 2), color, radius);
    }
}
