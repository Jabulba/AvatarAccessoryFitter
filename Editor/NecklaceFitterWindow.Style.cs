using System;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    // How the window looks: solid bars, framed boxes and one green button per step.
    public sealed partial class NecklaceFitterWindow
    {
        static bool Dark => EditorGUIUtility.isProSkin;

        static Color Tone(int dark, int light)
        {
            int rgb = Dark ? dark : light;
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        static Color BoxColor => Tone(0x303030, 0xd8d8d8);
        static Color BarColor => Tone(0x484848, 0xb6b6b6);
        static Color OpenBarColor => Tone(0x2c5d87, 0x3a72b0);
        static Color EdgeColor => Tone(0x242424, 0x9a9a9a);
        static Color ChosenEdge => Tone(0x5b9bd8, 0x2f6fb5);
        static Color GoColor => Tone(0x3d7a22, 0x3f8a26);
        static Color MutedColor => Tone(0xbdbdbd, 0x4a4a4a);

        enum Mood { Plain, Warning, Problem, Done }

        static (Color fill, Color edge, Color text) Colors(Mood mood) => mood switch
        {
            Mood.Warning => (Tone(0x40351d, 0xf6e6bd), Tone(0xa87a22, 0xb98a2c), Tone(0xffd68a, 0x5a3d00)),
            Mood.Problem => (Tone(0x452525, 0xf4d2ce), Tone(0xb8463e, 0xb8463e), Tone(0xffb8b0, 0x74170f)),
            Mood.Done => (Tone(0x24401a, 0xd5ebca), Tone(0x4f9a2e, 0x4f9a2e), Tone(0xc6f0b0, 0x1f4a10)),
            _ => (BoxColor, EdgeColor, EditorStyles.label.normal.textColor)
        };

        static void Fill(Rect rect, Color color, float radius = 4) =>
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Faded(color), 0, radius);

        static void Edge(Rect rect, Color color, float width = 1, float radius = 4) =>
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Faded(color), width, radius);

        static Color Faded(Color color) => GUI.enabled ? color : new Color(color.r, color.g, color.b, color.a * .45f);

        /// <summary>A framed box around everything drawn while it is open.</summary>
        sealed class Box : GUI.Scope
        {
            static readonly GUIStyle inside = new() { padding = new RectOffset(9, 9, 8, 8), margin = new RectOffset(0, 0, 0, 6) };

            internal Rect Rect { get; }

            internal Box(Mood mood = Mood.Plain)
            {
                Rect = EditorGUILayout.BeginVertical(inside);
                if (Event.current.type != EventType.Repaint) return;
                var (fill, edge, _) = Colors(mood);
                Fill(Rect, fill);
                Edge(Rect, edge);
            }

            protected override void CloseScope() => EditorGUILayout.EndVertical();
        }

        static GUIStyle Letters(GUIStyle source, Color color, int size = 0, bool bold = false, TextAnchor? anchor = null)
        {
            var style = new GUIStyle(source) { wordWrap = true, richText = true };
            if (size > 0) style.fontSize = size;
            if (bold) style.fontStyle = FontStyle.Bold;
            if (anchor.HasValue) style.alignment = anchor.Value;
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = color;
            return style;
        }

        static void Question(string text) => GUILayout.Label(text, Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 14, true));

        static void Say(string text) => GUILayout.Label(text, Letters(EditorStyles.label, EditorStyles.label.normal.textColor));

        static void Whisper(string text) => GUILayout.Label(text, Letters(EditorStyles.label, MutedColor, 11));

        static void Tell(string text, Mood mood, bool bold = false) => GUILayout.Label(text, Letters(EditorStyles.label, Colors(mood).text, 0, bold));

        static void Notice(string text, Mood mood)
        {
            using (new Box(mood)) Tell(text, mood);
        }

        /// <summary>The one button that leads on.</summary>
        static bool GoButton(string text, bool possible = true)
        {
            GUILayout.Space(4);
            using var disabled = new EditorGUI.DisabledScope(!possible);
            var style = Letters(EditorStyles.label, Faded(Color.white), 13, true, TextAnchor.MiddleCenter);
            style.padding = new RectOffset(8, 8, 7, 7);
            var content = new GUIContent(text);
            var rect = GUILayoutUtility.GetRect(content, style, GUILayout.ExpandWidth(true));
            Hand(rect);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = GUI.enabled && rect.Contains(Event.current.mousePosition);
                Fill(rect, hover ? GoColor * 1.18f + new Color(0, 0, 0, 1) : GUI.enabled ? GoColor : BarColor);
            }
            return GUI.Button(rect, content, style);
        }

        static bool Link(string text, string tip = null)
        {
            var content = new GUIContent(text, tip);
            var style = Letters(EditorStyles.label, Tone(0x7fb8ee, 0x1f5fa8), 11);
            style.wordWrap = false;
            var rect = GUILayoutUtility.GetRect(content, style, GUILayout.ExpandWidth(false));
            Hand(rect);
            bool clicked = GUI.Button(rect, content, style);
            if (Event.current.type == EventType.Repaint && GUI.enabled && rect.Contains(Event.current.mousePosition))
                EditorGUI.DrawRect(new Rect(rect.x + 2, rect.yMax - 2, rect.width - 4, 1), style.normal.textColor);
            return clicked;
        }

        /// <summary>One answer to a question. The chosen one is blue.</summary>
        static bool Tile(string title, string note, bool chosen, bool suggested)
        {
            var text = EditorStyles.label.normal.textColor;
            var style = Letters(EditorStyles.label, chosen ? Color.white : text);
            style.padding = new RectOffset(10, 10, 6, 6);
            var content = new GUIContent(note == null ? $"<b>{Plain(title)}</b>" : $"<b>{Plain(title)}</b>\n<size=11>{note}</size>");
            var rect = GUILayoutUtility.GetRect(content, style, GUILayout.ExpandWidth(true), GUILayout.MinWidth(120));
            Hand(rect);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = rect.Contains(Event.current.mousePosition);
                Fill(rect, chosen ? OpenBarColor : hover ? BarColor : BoxColor);
                Edge(rect, chosen ? ChosenEdge : EdgeColor, chosen ? 2 : 1);
            }
            bool clicked = GUI.Button(rect, content, style);
            if (suggested && Event.current.type == EventType.Repaint)
            {
                var tag = new GUIContent("Suggested");
                var small = Letters(EditorStyles.miniLabel, chosen ? Color.white : MutedColor);
                small.wordWrap = false;
                var size = small.CalcSize(tag);
                small.Draw(new Rect(rect.xMax - size.x - 8, rect.y + 5, size.x, size.y), tag, false, false, false, false);
            }
            GUILayout.Space(4);
            return clicked;
        }

        // Names of scene objects can hold anything.
        static string Plain(string name) => name.Replace("<", "<\u200b");

        static void Hand(Rect rect)
        {
            if (GUI.enabled) EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
        }

        /// <summary>A framed bar that opens and closes what is below it.</summary>
        static bool Bar(bool open, string title)
        {
            var rect = GUILayoutUtility.GetRect(0, 22, GUILayout.ExpandWidth(true));
            Hand(rect);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = rect.Contains(Event.current.mousePosition);
                Fill(rect, open || hover ? BarColor : BoxColor);
                Edge(rect, EdgeColor);
                EditorStyles.foldout.Draw(new Rect(rect.x + 6, rect.y + 3, 14, 16), false, false, open, false);
                var style = Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 0, false, TextAnchor.MiddleLeft);
                style.Draw(new Rect(rect.x + 22, rect.y, rect.width - 26, rect.height), title, false, false, false, false);
            }
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) open = !open;
            GUILayout.Space(4);
            return open;
        }

        /// <summary>A bar like that with a checkbox for everything in it.</summary>
        static bool CheckedBar(bool open, string title, string tip, string count, bool on, bool some, out bool clicked)
        {
            var rect = GUILayoutUtility.GetRect(0, 22, GUILayout.ExpandWidth(true));
            Hand(rect);
            var box = new Rect(rect.x + 22, rect.y + 2, 18, 18);
            if (Event.current.type == EventType.Repaint)
            {
                bool hover = rect.Contains(Event.current.mousePosition);
                Fill(rect, open || hover ? BarColor : BoxColor);
                Edge(rect, EdgeColor);
                EditorStyles.foldout.Draw(new Rect(rect.x + 6, rect.y + 3, 14, 16), false, false, open, false);
                var style = Letters(EditorStyles.label, EditorStyles.label.normal.textColor, 0, false, TextAnchor.MiddleLeft);
                style.Draw(new Rect(box.xMax + 2, rect.y, rect.width - box.width - 92, rect.height), title, false, false, false, false);
                Letters(EditorStyles.label, MutedColor, 11, false, TextAnchor.MiddleRight).Draw(new Rect(rect.xMax - 68, rect.y, 60, rect.height), count, false, false, false, false);
            }
            EditorGUI.showMixedValue = some;
            // The checkbox comes first, so that the bar does not take its click.
            EditorGUI.BeginChangeCheck();
            EditorGUI.Toggle(box, on);
            clicked = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            if (GUI.Button(rect, new GUIContent("", tip), GUIStyle.none)) open = !open;
            GUILayout.Space(4);
            return open;
        }

        static void Gap(float pixels = 6) => GUILayout.Space(pixels);

        static IDisposable Inset() => new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(8, 0, 0, 4) });
    }
}
