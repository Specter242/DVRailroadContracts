using System;
using UnityEngine;

namespace Contracts.Mod.Tablet
{
    /// <summary>How a plate, a box, or a line of text looks: its nine-sliced background, and its text.</summary>
    internal sealed class Look
    {
        public Sprite Sprite;
        public Color Tint = Color.white;
        public Color Text;
        public int Size;
        public bool Bold;
        public TextAnchor Align = TextAnchor.MiddleLeft;
        /// <summary>The smallest size best fit may shrink the text to.</summary>
        public int MinSize = 18;

        /// <summary>This look with its text in another color.</summary>
        public Look Tinted(Color text)
        {
            var l = (Look)MemberwiseClone();
            l.Text = text;
            return l;
        }

        /// <summary>This look with its text aligned another way.</summary>
        public Look Aligned(TextAnchor align)
        {
            var l = (Look)MemberwiseClone();
            l.Align = align;
            return l;
        }
    }

    /// <summary>
    /// The Comms Tablet's look, as its own apps have it (DVCommsTablet's <c>TabletArt</c> and
    /// <c>TabletSkin</c>, from AI Engineer's locked design): smoked iron plates shaded top to
    /// bottom with a hairline edge, cream text, brass for what is chosen. Pressables 64 canvas
    /// pixels tall or more, text 22 or more (the guest contract asks 56 and 26 for what is read
    /// first). The palette and plates are copied, not shared: a guest references nothing of the
    /// tablet's. Every size is in canvas pixels of the 1080 by 924 screen.
    /// </summary>
    internal static class TabletSkin
    {
        public const float W = 1080f, H = 924f;

        public static readonly Color Screen = Hex(0x100e0c);
        public static readonly Color Cream = Hex(0xefe6cf);
        public static readonly Color Soft = Hex(0xb8ab92);
        public static readonly Color Dim = Hex(0x8f8574);
        public static readonly Color Brass = Hex(0xc9a24a);
        public static readonly Color Amber = Hex(0xe0bf6a);
        public static readonly Color Ok = Hex(0x9fd36a);
        public static readonly Color Warn = Hex(0xe39a5c);

        /// <summary>How faint a plate that can't be pressed is drawn.</summary>
        public const float Faint = 0.45f;

        public static Look Plate, PlateOn, Here, Strip, Panel, Well;
        public static Look Text, TextBold, Small, SoftText, Section, Big, Title, Value, ValueOn, Note, Caption, PlateText, PlateTextOn;

        public static Sprite White;
        public static Texture2D ArrowRight, ArrowLeft;
        public static Font Font;

        private static bool built;

        public static void Build()
        {
            if (built && White != null)
                return;
            built = true;
            Font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            White = Sliced(Solid(Color.white), 0);
            ArrowRight = Triangle(32, false);
            ArrowLeft = Triangle(32, true);

            Look Box(Texture2D t) => new Look { Sprite = Sliced(t, 10) };
            Plate = Box(Rounded(Hex(0x3a332b), Hex(0x2a251f), Hex(0x5a4a33), 6));
            PlateOn = Box(Rounded(Hex(0x57462b), Hex(0x3d311f), Amber, 6));
            Here = Box(Rounded(Hex(0x2a2116), Hex(0x2a2116), Amber, 6, Brass));
            Strip = Box(Rounded(Hex(0x0b0a09), Hex(0x0b0a09), Hex(0x3a3027), 6));
            Well = Strip;
            Panel = Box(Rounded(Hex(0x1a1612), Hex(0x14110e), Hex(0x4b3a29), 8));

            Look Label(Color c, int size, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft) =>
                new Look { Text = c, Size = size, Bold = bold, Align = align };
            Text = Label(Cream, 27);
            TextBold = Label(Cream, 27, true);
            Small = Label(Cream, 24);
            SoftText = Label(Soft, 23);
            Section = Label(Soft, 26, true);
            Big = Label(Cream, 32, true);
            Title = Label(Amber, 30, true);
            Value = Label(Cream, 27, true, TextAnchor.MiddleRight);
            ValueOn = Label(Amber, 27, true, TextAnchor.MiddleRight);
            Note = Label(Soft, 25);
            Note.Align = TextAnchor.UpperLeft;
            Caption = Label(Dim, 18, true, TextAnchor.UpperLeft);
            PlateText = Label(Cream, 27, false, TextAnchor.MiddleCenter);
            PlateTextOn = Label(Amber, 27, true, TextAnchor.MiddleCenter);
        }

        public static string Two(string top, string bottom, Color under) =>
            string.IsNullOrEmpty(bottom) ? $"<b>{top}</b>" : $"<b>{top}</b>\n<size=22><color=#{ColorUtility.ToHtmlStringRGB(under)}>{bottom}</color></size>";

        private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        private static Sprite Sliced(Texture2D t, int border)
        {
            var s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }

        private static Texture2D Solid(Color color)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, color);
            t.Apply();
            return t;
        }

        /// <summary>A rounded plate, 32 pixels: its fill shaded top to bottom, a one-pixel edge, and optionally a bar down its left.</summary>
        private static Texture2D Rounded(Color top, Color bottom, Color edge, int radius, Color? bar = null)
        {
            const int n = 32;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color[n * n];
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, radius, n - radius), cy = Mathf.Clamp(y + 0.5f, radius, n - radius);
                    var d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - radius;
                    var fill = Color.Lerp(bottom, top, y / (float)(n - 1));
                    if (bar.HasValue && x < 5)
                        fill = bar.Value;
                    var c = d > -1.5f ? edge : fill;
                    c.a *= Mathf.Clamp01(0.5f - d);
                    px[y * n + x] = c;
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        /// <summary>A white triangle pointing right, or left.</summary>
        private static Texture2D Triangle(int size, bool left)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
            };
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    // Points (0.2, 0.15), (0.2, 0.85), (0.85, 0.5) in [0, 1], mirrored for left.
                    var u = (x + 0.5f) / size;
                    if (left)
                        u = 1f - u;
                    var v = (y + 0.5f) / size;
                    var halfHeight = 0.35f * (0.85f - u) / 0.65f;
                    var inside = Mathf.Min(u - 0.2f, Mathf.Min(halfHeight - Mathf.Abs(v - 0.5f), 0.85f - u)) * size;
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(inside + 0.5f));
                }
            t.SetPixels(pixels);
            t.Apply();
            return t;
        }

        // ---- The app's icon ------------------------------------------------------
        // A few shapes in a unit square, y up, drawn by their distance fields, as the Comms
        // Tablet draws its own apps' symbols: a clipboard, its clip, and three lines of terms,
        // the last short with a tick after it.

        /// <summary>The home screen's symbol: white on clear, 192 pixels, made once.</summary>
        public static Texture2D Icon()
        {
            const int size = 192;
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                    // The board, as a thick outline.
                    var d = Math.Abs(RoundBox(u, v, 0.5f, 0.46f, 0.27f, 0.34f, 0.06f)) - 0.045f;
                    // The clip across its top.
                    d = Math.Min(d, RoundBox(u, v, 0.5f, 0.8f, 0.12f, 0.07f, 0.03f));
                    // Lines of terms.
                    d = Math.Min(d, Line(u, v, 0.35f, 0.6f, 0.65f, 0.6f, 0.07f));
                    d = Math.Min(d, Line(u, v, 0.35f, 0.45f, 0.65f, 0.45f, 0.07f));
                    d = Math.Min(d, Line(u, v, 0.35f, 0.3f, 0.47f, 0.3f, 0.07f));
                    // A tick after the last.
                    d = Math.Min(d, Line(u, v, 0.53f, 0.31f, 0.58f, 0.25f, 0.065f));
                    d = Math.Min(d, Line(u, v, 0.58f, 0.25f, 0.68f, 0.37f, 0.065f));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(0.5f - d * size) * 255f));
                }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Contracts_CommsTabletIcon",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static float RoundBox(float x, float y, float cx, float cy, float halfWidth, float halfHeight, float radius)
        {
            float qx = Mathf.Abs(x - cx) - halfWidth + radius, qy = Mathf.Abs(y - cy) - halfHeight + radius;
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        private static float Line(float x, float y, float ax, float ay, float bx, float by, float width)
        {
            float dx = bx - ax, dy = by - ay;
            var t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            float cx = ax + t * dx - x, cy = ay + t * dy - y;
            return Mathf.Sqrt(cx * cx + cy * cy) - width * 0.5f;
        }
    }
}
