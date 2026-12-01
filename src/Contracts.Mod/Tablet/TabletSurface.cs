using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Contracts.Mod.Tablet
{
    /// <summary>Where a screen's pressable plates go: the Comms Tablet's button slots, one a plate.</summary>
    internal interface ITabletButtons
    {
        int Count { get; }

        /// <summary>Puts slot <paramref name="index"/> over a plate (canvas pixels), taking presses or not (a faint plate).</summary>
        void Place(int index, Rect canvas, bool active);

        void HideFrom(int index);

        /// <summary>Where slot <paramref name="index"/> was last put.</summary>
        Rect RectOf(int index);
    }

    /// <summary>
    /// One Comms Tablet screen's canvas, drawn by a pass of the Contracts app's pages
    /// (<see cref="ContractsTablet"/>). The pages draw as with an immediate-mode GUI (a plate
    /// returns true when it was pressed); the surface keeps the canvas's images and texts and
    /// the screen's button slots from pass to pass, reusing them in order, and hides what a
    /// pass didn't use. A press on a slot is held until the next pass, where the plate in the
    /// place pressed reports it: plates keep their places, so a press finds its plate even if
    /// other plates came or went in between.
    ///
    /// The Comms Tablet's own <c>TabletSurface</c> (DVCommsTablet src/CommsTablet/Tablet,
    /// itself AI Engineer's), copied: a guest shares no assembly with the tablet
    /// (DVCommsTablet docs/guest-apps.md), so it draws with a copy of its own.
    /// </summary>
    internal sealed class TabletSurface
    {
        /// <summary>Thrown by a page after a press that changes what it shows: the pass starts over.</summary>
        internal sealed class Redraw : Exception
        {
        }

        public static TabletSurface Current { get; private set; }

        /// <summary>The screen canvas's dynamic pixels per unit: its text is laid out at this scale.</summary>
        public const float TextScale = 2f;

        private const float LineSpacing = 0.95f;

        private readonly RectTransform root;
        private readonly ITabletButtons buttons;
        private readonly List<Image> images = new List<Image>();
        private readonly List<Text> texts = new List<Text>();
        private readonly List<RawImage> pictures = new List<RawImage>();
        private int imageUsed, textUsed, pictureUsed, buttonUsed, order;
        private Rect? pending;

        public TabletSurface(RectTransform root, ITabletButtons buttons)
        {
            this.root = root;
            this.buttons = buttons;
        }

        /// <summary>A press on button slot <paramref name="slot"/>, for the next pass: on the plate where that slot was put.</summary>
        public void Press(int slot) => pending = buttons.RectOf(slot);

        /// <summary>After a press that changes what the pages show: the pass starts again on what they show now.</summary>
        public void Restart() => throw new Redraw();

        /// <summary>Draws the canvas with <paramref name="draw"/>; a page that changes what it shows mid-pass is drawn again.</summary>
        public void Run(Action draw)
        {
            TabletSkin.Build();
            Current = this;
            try
            {
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    Begin();
                    try
                    {
                        draw();
                        End();
                        return;
                    }
                    catch (Redraw)
                    {
                        pending = null;
                    }
                }
                End();
            }
            finally
            {
                Current = null;
                pending = null;
            }
        }

        private void Begin()
        {
            imageUsed = textUsed = pictureUsed = buttonUsed = order = 0;
        }

        private void End()
        {
            for (var i = imageUsed; i < images.Count; i++)
                if (images[i].enabled)
                    images[i].enabled = false;
            for (var i = textUsed; i < texts.Count; i++)
                if (texts[i].enabled)
                    texts[i].enabled = false;
            for (var i = pictureUsed; i < pictures.Count; i++)
                if (pictures[i].enabled)
                    pictures[i].enabled = false;
            buttons.HideFrom(buttonUsed);
        }

        private T Node<T>(List<T> pool, ref int used, string name) where T : Graphic
        {
            T g;
            if (used < pool.Count)
                g = pool[used];
            else
            {
                // On the region's layer, the tablet's isolated screen layer (guest-apps.md, "The screen").
                var go = new GameObject(name, typeof(RectTransform));
                go.layer = root.gameObject.layer;
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
                g = go.AddComponent<T>();
                g.raycastTarget = false;
                pool.Add(g);
            }
            used++;
            if (!g.enabled)
                g.enabled = true;
            // Later draws lie over earlier ones.
            if (g.transform.GetSiblingIndex() != order)
                g.transform.SetSiblingIndex(order);
            order++;
            return g;
        }

        private static void Place(Graphic g, Rect r)
        {
            var rt = g.rectTransform;
            var pos = new Vector2(r.x, -r.y);
            if (rt.anchoredPosition != pos)
                rt.anchoredPosition = pos;
            if (rt.sizeDelta != r.size)
                rt.sizeDelta = r.size;
        }

        public void Fill(Rect r, Color c) => Image(r, TabletSkin.White, c);

        public void Box(Rect r, Look look, float alpha = 1f)
        {
            if (look?.Sprite == null)
                return;
            var tint = look.Tint;
            tint.a *= alpha;
            Image(r, look.Sprite, tint);
        }

        private void Image(Rect r, Sprite sprite, Color c)
        {
            var image = Node(images, ref imageUsed, "box");
            if (image.sprite != sprite)
            {
                image.sprite = sprite;
                image.type = sprite.border != Vector4.zero ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
            }
            if (image.color != c)
                image.color = c;
            Place(image, r);
        }

        public void Picture(Rect r, Texture texture, Color tint)
        {
            if (texture == null)
                return;
            var raw = Node(pictures, ref pictureUsed, "picture");
            if (raw.texture != texture)
                raw.texture = texture;
            if (raw.color != tint)
                raw.color = tint;
            Place(raw, r);
        }

        public void Label(Rect r, string text, Look look, float alpha = 1f)
        {
            if (string.IsNullOrEmpty(text) || look == null)
                return;
            var t = Node(texts, ref textUsed, "text");
            if (t.font != TabletSkin.Font)
            {
                t.font = TabletSkin.Font;
                t.supportRichText = true;
                t.resizeTextForBestFit = true;
                t.verticalOverflow = VerticalWrapMode.Truncate;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.lineSpacing = LineSpacing;
            }
            if (t.text != text)
                t.text = text;
            if (t.fontSize != look.Size)
                t.fontSize = look.Size;
            if (t.resizeTextMaxSize != look.Size)
                t.resizeTextMaxSize = look.Size;
            var minSize = Math.Min(look.MinSize, look.Size);
            if (t.resizeTextMinSize != minSize)
                t.resizeTextMinSize = minSize;
            var style = look.Bold ? FontStyle.Bold : FontStyle.Normal;
            if (t.fontStyle != style)
                t.fontStyle = style;
            if (t.alignment != look.Align)
                t.alignment = look.Align;
            var c = look.Text;
            c.a *= alpha;
            if (t.color != c)
                t.color = c;
            Place(t, r);
        }

        private static readonly TextGenerator measurer = new TextGenerator();
        private static readonly Dictionary<string, float> measured = new Dictionary<string, float>();

        /// <summary>
        /// How tall <paramref name="text"/> is in <paramref name="look"/>, wrapped to
        /// <paramref name="width"/> canvas pixels at its full size, laid out as
        /// <see cref="Label"/> lays it out on the screen's canvas.
        /// </summary>
        public static float Measure(string text, Look look, float width)
        {
            if (string.IsNullOrEmpty(text) || look == null)
                return 0f;
            TabletSkin.Build();
            var inner = Math.Max(1f, width);
            var key = $"{look.Size}|{look.Bold}|{inner:F0}|{text}";
            if (measured.TryGetValue(key, out var height))
                return height;
            var settings = new TextGenerationSettings
            {
                font = TabletSkin.Font,
                fontSize = look.Size,
                fontStyle = look.Bold ? FontStyle.Bold : FontStyle.Normal,
                lineSpacing = LineSpacing,
                richText = true,
                scaleFactor = TextScale,
                color = Color.white,
                generationExtents = new Vector2(inner, 0f),
                pivot = Vector2.zero,
                textAnchor = TextAnchor.UpperLeft,
                horizontalOverflow = HorizontalWrapMode.Wrap,
                verticalOverflow = VerticalWrapMode.Overflow,
                resizeTextForBestFit = false,
                updateBounds = true,
                generateOutOfBounds = true,
            };
            height = measurer.GetPreferredHeight(text, settings) / TextScale;
            if (measured.Count > 2000)
                measured.Clear();
            measured[key] = height;
            return height;
        }

        /// <summary>
        /// A plate: its box and a button slot over it, its text drawn by the caller. True when
        /// the slot was pressed. Every plate takes its slot, pressable or not, so a slot stays the
        /// same plate from pass to pass; a disabled plate is drawn faint and takes no press.
        /// </summary>
        public bool Plate(Rect r, Look look, bool enabled)
        {
            Box(r, look, enabled ? 1f : TabletSkin.Faint);
            if (buttonUsed >= buttons.Count)
                return false;
            var slot = buttonUsed++;
            buttons.Place(slot, r, enabled);
            if (pending != r)
                return false;
            pending = null;
            return enabled;
        }
    }
}
