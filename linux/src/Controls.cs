using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;

namespace RomCon
{
    /// <summary>A font the window uses, with the height of one of its lines.</summary>
    sealed class UiFont
    {
        public readonly Typeface Typeface;
        public readonly double Size;
        double lineHeight;

        public UiFont(FontFamily family, double size, FontWeight weight = FontWeight.Normal)
        {
            Typeface = new Typeface(family, FontStyle.Normal, weight);
            Size = size;
        }

        /// <summary>Whole pixels, like a Windows Font.Height, so lines stacked from it stay on pixel boundaries.</summary>
        public double LineHeight
        {
            get
            {
                if (lineHeight == 0)
                {
                    using (var layout = new TextLayout("Ag", Typeface, Size, null)) lineHeight = Math.Ceiling(layout.Height);
                }
                return lineHeight;
            }
        }
    }

    enum Glyph { None, Pause, Play, Copy, Check, Phone }

    /// <summary>
    /// Shared fonts, icons and drawing helpers. Sizes are the Windows app's 96-DPI pixels; Avalonia scales them for the screen.
    /// The fonts travel with RomCon: Selawik is Microsoft's open stand-in for Segoe UI, and Cascadia Mono is the Windows
    /// app's monospace font.
    /// </summary>
    static class Ui
    {
        const string Fonts = "avares://RomCon/assets/fonts#";
        public static readonly FontFamily Sans = new FontFamily(Fonts + "Selawik");
        public static readonly FontFamily SansSemibold = new FontFamily(Fonts + "Selawik Semibold");
        public static readonly FontFamily MonoFamily = new FontFamily(Fonts + "Cascadia Mono");

        // Windows point sizes times 4/3.
        public static readonly UiFont Body = new UiFont(Sans, 14);
        public static readonly UiFont Small = new UiFont(Sans, 12.67);
        public static readonly UiFont Strong = new UiFont(SansSemibold, 14, FontWeight.SemiBold);
        public static readonly UiFont Title = new UiFont(SansSemibold, 18, FontWeight.SemiBold);
        public static readonly UiFont Pin = new UiFont(Sans, 34, FontWeight.Bold);
        public static readonly UiFont Mono = new UiFont(MonoFamily, 13);
        public static readonly UiFont MonoSmall = new UiFont(MonoFamily, 12);

        public const double IconSize = 14, SmallIconSize = 11;

        static Cursor hand;
        public static Cursor Hand => hand ??= new Cursor(StandardCursorType.Hand);

        public static TextLayout Layout(string text, UiFont font, Color color, double maxWidth = double.PositiveInfinity, bool wrap = false,
                                        TextAlignment align = TextAlignment.Left)
        {
            return new TextLayout(text ?? "", font.Typeface, font.Size, new SolidColorBrush(color),
                textAlignment: align,
                textWrapping: wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                textTrimming: wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                maxWidth: Math.Max(1, maxWidth),
                maxLines: wrap ? 0 : 1);
        }

        public static double TextWidth(string text, UiFont font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            using (var layout = Layout(text, font, Colors.Black)) return Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
        }

        public static double TextHeight(string text, UiFont font, double width)
        {
            if (string.IsNullOrEmpty(text)) return font.LineHeight;
            using (var layout = Layout(text, font, Colors.Black, width, true)) return Math.Max(font.LineHeight, Math.Ceiling(layout.Height));
        }

        /// <summary>One line of text in the box, centred top to bottom, with an ellipsis if it doesn't fit.</summary>
        public static void DrawLine(DrawingContext g, string text, UiFont font, Color color, Rect box, TextAlignment align = TextAlignment.Left)
        {
            if (string.IsNullOrEmpty(text) || box.Width <= 0) return;
            // The layout itself centres or right-aligns the text within the box's width.
            using (var layout = Layout(text, font, color, box.Width, false, align))
            {
                layout.Draw(g, new Point(box.X, box.Y + Math.Round((box.Height - layout.Height) / 2)));
            }
        }

        public static void FillRound(DrawingContext g, Color color, Rect r, double radius)
        {
            g.DrawRectangle(new SolidColorBrush(color), null, r, radius, radius);
        }

        public static void StrokeRound(DrawingContext g, Color color, Rect r, double radius, double width)
        {
            r = r.Deflate(width / 2);
            double rr = Math.Max(0, radius - width / 2);
            g.DrawRectangle(null, new Pen(new SolidColorBrush(color), width), r, rr, rr);
        }

        public static void FillCircle(DrawingContext g, Color color, Rect r)
        {
            g.DrawEllipse(new SolidColorBrush(color), null, r.Center, r.Width / 2, r.Height / 2);
        }

        public static void FillRect(DrawingContext g, Color color, Rect r)
        {
            g.DrawRectangle(new SolidColorBrush(color), null, r);
        }

        /// <summary>
        /// The Windows app's Segoe MDL2 icons, drawn as thin line art on a 16-unit grid and scaled to <paramref name="size"/>,
        /// centred in the box.
        /// </summary>
        public static void DrawGlyph(DrawingContext g, Glyph glyph, Color color, Rect box, double size)
        {
            if (glyph == Glyph.None) return;
            double s = size / 16;
            double x = Math.Round(box.X + (box.Width - size) / 2), y = Math.Round(box.Y + (box.Height - size) / 2);
            var brush = new SolidColorBrush(color);
            var pen = new Pen(brush, 1.25, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            using (g.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(x, y)))
            {
                switch (glyph)
                {
                    case Glyph.Pause:
                        g.DrawLine(new Pen(brush, 1.6, lineCap: PenLineCap.Round), new Point(5, 2.5), new Point(5, 13.5));
                        g.DrawLine(new Pen(brush, 1.6, lineCap: PenLineCap.Round), new Point(11, 2.5), new Point(11, 13.5));
                        break;
                    case Glyph.Play:
                        g.DrawGeometry(null, pen, Geometry.Parse("M 4,2 L 13.5,8 L 4,14 Z"));
                        break;
                    case Glyph.Copy:
                        g.DrawGeometry(null, pen, Geometry.Parse("M 5.5,4 L 5.5,2.5 Q 5.5,1.5 6.5,1.5 L 13,1.5 Q 14,1.5 14,2.5 L 14,10 Q 14,11 13,11 L 11.5,11"));
                        g.DrawRectangle(null, pen, new Rect(2, 4.5, 9, 10), 1, 1);
                        break;
                    case Glyph.Check:
                        g.DrawGeometry(null, new Pen(brush, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse("M 2,8.5 L 6,12.5 L 14,3.5"));
                        break;
                    case Glyph.Phone:
                        g.DrawRectangle(null, pen, new Rect(4, 1, 8, 14), 1.5, 1.5);
                        g.DrawLine(pen, new Point(7, 12.5), new Point(9, 12.5));
                        break;
                }
            }
        }

        /// <summary>True while the control has focus that came from the keyboard, which is when it shows a focus ring.</summary>
        public static bool ShowsFocus(Control c)
        {
            return c.IsFocused && c.Classes.Contains(":focus-visible");
        }
    }

    /// <summary>
    /// A panel that paints itself under its children. (Avalonia's Panel only paints a background brush, and won't let a
    /// subclass do more.)
    /// </summary>
    abstract class PaintedPanel : Control, ICustomHitTest
    {
        public Controls Children { get; } = new Controls();

        protected PaintedPanel()
        {
            Children.CollectionChanged += ChildrenChanged;
        }

        void ChildrenChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    var added = e.NewItems.OfType<Control>().ToList();
                    LogicalChildren.InsertRange(e.NewStartingIndex, added);
                    VisualChildren.InsertRange(e.NewStartingIndex, added);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    var removed = e.OldItems.OfType<Control>().ToList();
                    LogicalChildren.RemoveAll(removed);
                    VisualChildren.RemoveAll(removed);
                    break;
                default:
                    LogicalChildren.Clear();
                    VisualChildren.Clear();
                    LogicalChildren.AddRange(Children);
                    VisualChildren.AddRange(Children);
                    break;
            }
            InvalidateMeasure();
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }

    /// <summary>
    /// A page laid out by hand, as the Windows app's are: a layout function places each child and adds the rounded cards
    /// painted behind them, from the page's size.
    /// </summary>
    sealed class CardPage : PaintedPanel
    {
        struct Shape
        {
            public Rect Bounds;
            public Surface Fill;
            public double Radius;
            public bool Line;
        }

        readonly List<Shape> shapes = new List<Shape>();
        readonly Dictionary<Control, Rect> places = new Dictionary<Control, Rect>();
        Size laidOut = new Size(-1, -1);

        /// <summary>Places the children for the given size, with <see cref="Place"/> and <see cref="AddCard"/>.</summary>
        public Action<Size> Layout;

        /// <summary>Paints extras over the cards, such as the status dot.</summary>
        public Action<DrawingContext> Paint;

        public void Place(Control c, double x, double y, double w, double h)
        {
            places[c] = new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
        }

        public Rect PlaceOf(Control c)
        {
            return places.TryGetValue(c, out Rect r) ? r : default;
        }

        public void AddCard(Rect bounds, Surface fill, double radius)
        {
            shapes.Add(new Shape { Bounds = bounds, Fill = fill, Radius = radius });
        }

        /// <summary>A hairline divider in the theme's line colour.</summary>
        public void AddLine(Rect bounds)
        {
            shapes.Add(new Shape { Bounds = bounds, Line = true });
        }

        /// <summary>Lays the page out again, at the next layout pass.</summary>
        public void Relayout()
        {
            laidOut = new Size(-1, -1);
            InvalidateMeasure();
            InvalidateArrange();
            InvalidateVisual();
        }

        void Run(Size size)
        {
            if (size == laidOut) return;
            laidOut = size;
            shapes.Clear();
            places.Clear();
            if (size.Width > 0 && size.Height > 0) Layout?.Invoke(size);
            foreach (var child in Children)
            {
                var r = PlaceOf(child);
                child.Measure(r.Size);
            }
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available)
        {
            var size = new Size(double.IsInfinity(available.Width) ? 0 : available.Width, double.IsInfinity(available.Height) ? 0 : available.Height);
            Run(size);
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Run(finalSize);
            foreach (var child in Children) child.Arrange(PlaceOf(child));
            return finalSize;
        }

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            Ui.FillRect(g, p.Bg, new Rect(Bounds.Size));
            foreach (var s in shapes)
            {
                if (s.Line) Ui.FillRect(g, p.Line, s.Bounds);
                else Ui.FillRound(g, p.Of(s.Fill), s.Bounds, s.Radius);
            }
            Paint?.Invoke(g);
        }
    }

    /// <summary>The strip that holds the tabs, with a hairline under it.</summary>
    sealed class TabBar : PaintedPanel
    {
        public const double BarHeight = 41;

        public TabBar()
        {
            Height = BarHeight;
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (var child in Children) child.Measure(new Size(((TabButton)child).FitWidth(), BarHeight - 1));
            return new Size(0, BarHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double x = 24;
            foreach (var child in Children)
            {
                double w = ((TabButton)child).FitWidth();
                child.Arrange(new Rect(x, 0, w, BarHeight - 1));
                x += w + 20;
            }
            return finalSize;
        }

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            Ui.FillRect(g, p.Bg, new Rect(Bounds.Size));
            Ui.FillRect(g, p.Line, new Rect(0, Bounds.Height - 1, Bounds.Width, 1));
        }
    }

    /// <summary>Static text in a theme colour. Wraps when asked, otherwise ends with an ellipsis.</summary>
    sealed class Caption : Control
    {
        string text;
        Tone tone;
        public UiFont Font;
        public bool Wrap;
        public bool AlignRight;

        public Caption(string text, UiFont font, Tone tone = Tone.Text, bool wrap = false)
        {
            this.text = text ?? "";
            Font = font;
            this.tone = tone;
            Wrap = wrap;
            IsHitTestVisible = false;
            AutomationProperties.SetName(this, this.text);
        }

        public string Text
        {
            get { return text; }
            set
            {
                value ??= "";
                if (value == text) return;
                text = value;
                AutomationProperties.SetName(this, value);
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public Tone Tone
        {
            get { return tone; }
            set { tone = value; InvalidateVisual(); }
        }

        public double LineHeight => Font.LineHeight;

        public double NaturalWidth => Ui.TextWidth(text, Font);

        public double HeightFor(double width)
        {
            return Wrap ? Ui.TextHeight(text, Font, width) : Font.LineHeight;
        }

        protected override Size MeasureOverride(Size available)
        {
            if (Wrap)
            {
                double w = double.IsInfinity(available.Width) ? NaturalWidth : available.Width;
                return new Size(Math.Min(w, NaturalWidth), HeightFor(w));
            }
            return new Size(Math.Min(available.Width, NaturalWidth), Font.LineHeight);
        }

        public override void Render(DrawingContext g)
        {
            var color = Palette.Current.Of(tone);
            using (var layout = Ui.Layout(text, Font, color, Bounds.Width, Wrap, AlignRight ? TextAlignment.Right : TextAlignment.Left))
            {
                layout.Draw(g, new Point(0, 0));
            }
        }
    }

    enum ButtonKind { Primary, Outline, Ghost }

    /// <summary>A flat rounded button. It is still a real Button, so the keyboard and screen readers treat it as one.</summary>
    sealed class FlatButton : Button, ICustomHitTest
    {
        public ButtonKind Kind = ButtonKind.Outline;
        public Surface Surface = Surface.Card;
        public UiFont Font = Ui.Small;
        Tone? glyphTone;
        Glyph glyph;
        string text = "";

        static FlatButton()
        {
            AffectsRender<FlatButton>(IsPointerOverProperty, IsPressedProperty, IsEnabledProperty, IsFocusedProperty);
        }

        public FlatButton()
        {
            Cursor = Ui.Hand;
        }

        // No template: it paints itself, as the Windows one does.
        protected override Type StyleKeyOverride => typeof(FlatButton);

        public string Text
        {
            get { return text; }
            set
            {
                text = value ?? "";
                AutomationProperties.SetName(this, text);
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        /// <summary>An icon drawn before the text, or on its own when there is no text.</summary>
        public Glyph Glyph
        {
            get { return glyph; }
            set { glyph = value; InvalidateVisual(); }
        }

        public Tone? GlyphTone
        {
            get { return glyphTone; }
            set { glyphTone = value; InvalidateVisual(); }
        }

        public double FitWidth()
        {
            return 28 + Ui.TextWidth(text, Font) + (glyph == Glyph.None ? 0 : Ui.SmallIconSize + 8);
        }

        protected override Size MeasureOverride(Size available)
        {
            return new Size(FitWidth(), 34);
        }

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            Color surface = p.Of(Surface);
            Color onSurface = Surface == Surface.PrimaryC ? p.OnPrimaryC : p.Text;
            double press = IsPressed ? 0.16 : IsPointerOver ? 0.08 : 0;
            var box = new Rect(Bounds.Size);
            const double radius = 6;
            Color fill, fore;

            if (Kind == ButtonKind.Primary)
            {
                fill = Palette.Blend(p.Primary, p.OnPrimary, press);
                fore = p.OnPrimary;
                Ui.FillRound(g, fill, box, radius);
            }
            else
            {
                fill = Palette.Blend(surface, onSurface, press);
                fore = Kind == ButtonKind.Ghost ? (Surface == Surface.PrimaryC ? p.OnPrimaryC : p.Muted) : onSurface;
                if (press > 0) Ui.FillRound(g, fill, box, radius);
                if (Kind == ButtonKind.Outline) Ui.StrokeRound(g, Surface == Surface.PrimaryC ? p.OnPrimaryC : p.Outline, box, radius, 1);
            }
            if (!IsEffectivelyEnabled) fore = Palette.Blend(fore, Kind == ButtonKind.Primary ? fill : surface, 0.5);

            bool hasText = text.Length > 0;
            double glyphWidth = glyph == Glyph.None ? 0 : Ui.SmallIconSize;
            double textWidth = hasText ? Ui.TextWidth(text, Font) : 0;
            double gap = glyph != Glyph.None && hasText ? 8 : 0;
            double x = Math.Round((box.Width - glyphWidth - gap - textWidth) / 2);
            if (glyph != Glyph.None)
            {
                Color glyphColor = glyphTone.HasValue ? p.Of(glyphTone.Value) : fore;
                Ui.DrawGlyph(g, glyph, glyphColor, new Rect(x, 0, glyphWidth, box.Height), Ui.SmallIconSize);
            }
            if (hasText) Ui.DrawLine(g, text, Font, fore, new Rect(x + glyphWidth + gap, 0, textWidth + 2, box.Height));

            if (Ui.ShowsFocus(this)) Ui.StrokeRound(g, fore, box.Deflate(2), radius - 2, 1);
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }

    /// <summary>A setting with a switch on the right. It is a ToggleButton underneath.</summary>
    sealed class ToggleRow : ToggleButton, ICustomHitTest
    {
        string text;

        static ToggleRow()
        {
            AffectsRender<ToggleRow>(IsCheckedProperty, IsPointerOverProperty, IsEnabledProperty, IsFocusedProperty);
        }

        public ToggleRow(string text)
        {
            Cursor = Ui.Hand;
            Text = text;
        }

        protected override Type StyleKeyOverride => typeof(ToggleRow);

        public string Text
        {
            get { return text; }
            set
            {
                text = value ?? "";
                AutomationProperties.SetName(this, text);
                InvalidateVisual();
            }
        }

        public bool On
        {
            get { return IsChecked == true; }
            set { IsChecked = value; }
        }

        protected override Size MeasureOverride(Size available) => new Size(0, 40);

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            double w = Bounds.Width, h = Bounds.Height;
            const double trackW = 38, trackH = 22, thumb = 14, inset = 4;
            var track = new Rect(w - trackW - 3, Math.Round((h - trackH) / 2), trackW, trackH);
            Color textColor = IsEffectivelyEnabled ? p.Text : p.Muted;
            Ui.DrawLine(g, text, Ui.Body, textColor, new Rect(0, 0, Math.Max(0, track.Left - 12), h));

            double thumbY = track.Top + (trackH - thumb) / 2;
            if (On)
            {
                Color on = IsEffectivelyEnabled ? p.Primary : Palette.Blend(p.Primary, p.Card, 0.5);
                Ui.FillRound(g, on, track, trackH / 2);
                Ui.FillCircle(g, p.OnPrimary, new Rect(track.Right - inset - thumb, thumbY, thumb, thumb));
            }
            else
            {
                Color off = IsEffectivelyEnabled ? p.Outline : Palette.Blend(p.Outline, p.Card, 0.5);
                Ui.StrokeRound(g, off, track, trackH / 2, 1.5);
                Ui.FillCircle(g, off, new Rect(track.Left + inset, thumbY, thumb, thumb));
            }

            if (Ui.ShowsFocus(this))
            {
                var ring = track.Inflate(3);
                Ui.StrokeRound(g, p.Text, ring, ring.Height / 2, 1);
            }
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }

    /// <summary>One of the two page tabs. A RadioButton underneath, so only one is chosen.</summary>
    sealed class TabButton : RadioButton, ICustomHitTest
    {
        readonly string text;

        static TabButton()
        {
            AffectsRender<TabButton>(IsCheckedProperty, IsPointerOverProperty, IsFocusedProperty);
        }

        public TabButton(string text)
        {
            this.text = text;
            GroupName = "romcon-tabs";
            Cursor = Ui.Hand;
            AutomationProperties.SetName(this, text);
        }

        protected override Type StyleKeyOverride => typeof(TabButton);

        public double FitWidth() => Ui.TextWidth(text, Ui.Strong) + 8;

        protected override Size MeasureOverride(Size available) => new Size(FitWidth(), TabBar.BarHeight - 1);

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            bool on = IsChecked == true;
            Color fore = on ? p.Primary : IsPointerOver ? p.Text : p.Muted;
            var box = new Rect(Bounds.Size);
            Ui.DrawLine(g, text, Ui.Strong, fore, box, TextAlignment.Center);
            if (on) Ui.FillRect(g, p.Primary, new Rect(0, box.Height - 2, box.Width, 2));
            if (Ui.ShowsFocus(this)) Ui.StrokeRound(g, p.Text, new Rect(0, 8, box.Width, box.Height - 16), 4, 1);
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }

    /// <summary>A theme choice with a small preview of its colours. A RadioButton underneath.</summary>
    sealed class ThemeTile : RadioButton, ICustomHitTest
    {
        public readonly ThemeMode Mode;

        static ThemeTile()
        {
            AffectsRender<ThemeTile>(IsCheckedProperty, IsPointerOverProperty, IsFocusedProperty);
        }

        public ThemeTile(ThemeMode mode)
        {
            Mode = mode;
            GroupName = "romcon-theme";
            Cursor = Ui.Hand;
            AutomationProperties.SetName(this, Palette.Label(mode));
        }

        protected override Type StyleKeyOverride => typeof(ThemeTile);

        protected override Size MeasureOverride(Size available) => new Size(0, 52);

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            bool on = IsChecked == true;
            double w = Bounds.Width, h = Bounds.Height;
            var box = new Rect(Bounds.Size);
            const double radius = 8;
            Ui.FillRound(g, IsPointerOver && !on ? Palette.Blend(p.Inset, p.Text, 0.04) : p.Inset, box, radius);
            Ui.StrokeRound(g, on ? p.Primary : p.Line, box, radius, 2);

            // Preview: the theme's background with a card and an accent dot on it.
            Palette look = Mode == ThemeMode.Dark ? Palette.Dark : Mode == ThemeMode.Black ? Palette.Black : Palette.Light;
            var swatch = new Rect(10, Math.Round((h - 26) / 2), 34, 26);
            Ui.FillRound(g, look.Bg, swatch, 4);
            if (Mode == ThemeMode.System)
            {
                using (g.PushClip(new Rect(swatch.X + swatch.Width / 2, swatch.Y, swatch.Width / 2, swatch.Height)))
                {
                    Ui.FillRound(g, Palette.Dark.Bg, swatch, 4);
                }
            }
            Ui.StrokeRound(g, p.Outline, swatch, 4, 1);
            Color bar = Mode == ThemeMode.System ? Palette.Dark.Outline : look.Line;
            Ui.FillRound(g, bar, new Rect(swatch.X + 4, swatch.Bottom - 12, 15, 8), 2);
            Ui.FillCircle(g, look.Primary, new Rect(swatch.Right - 10, swatch.Bottom - 11, 6, 6));

            double check = Ui.SmallIconSize;
            double textLeft = swatch.Right + 9, textRight = w - 8 - check - 6;
            Ui.DrawLine(g, Palette.Label(Mode), Ui.Small, p.Text, new Rect(textLeft, 0, Math.Max(0, textRight - textLeft), h));
            if (on) Ui.DrawGlyph(g, Glyph.Check, p.Primary, new Rect(w - 8 - check, 0, check, h), check);

            if (Ui.ShowsFocus(this)) Ui.StrokeRound(g, p.Text, box.Deflate(4), radius - 4, 1);
        }

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);
    }

    /// <summary>A paired phone: its name, when it was last here, and a button to remove it.</summary>
    sealed class PhoneRow : PaintedPanel
    {
        public const double RowHeight = 56;
        public readonly FlatButton Remove = new FlatButton { Kind = ButtonKind.Ghost, Text = "Remove" };
        public string DeviceId { get; private set; }
        public string DeviceName { get; private set; }
        string status = "";
        bool live;

        public PhoneRow()
        {
            Height = RowHeight;
            Children.Add(Remove);
        }

        public void Set(string id, string name, string statusText, bool isLive)
        {
            DeviceId = id;
            DeviceName = name;
            status = statusText;
            live = isLive;
            AutomationProperties.SetName(this, name + ", " + statusText);
            AutomationProperties.SetName(Remove, "Remove " + name);
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available)
        {
            Remove.Measure(new Size(Remove.FitWidth(), 30));
            return new Size(0, RowHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double w = Remove.FitWidth(), h = 30;
            Remove.Arrange(new Rect(finalSize.Width - w, Math.Round((finalSize.Height - 1 - h) / 2), w, h));
            return finalSize;
        }

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            double width = Bounds.Width, body = Bounds.Height - 1;
            // The phone in a round badge, lit while it's connected, like the PCs in the phone app.
            const double badge = 36;
            var circle = new Rect(0, Math.Round((body - badge) / 2), badge, badge);
            Ui.FillCircle(g, live ? p.PrimaryC : p.Line, circle);
            Ui.DrawGlyph(g, Glyph.Phone, live ? p.OnPrimaryC : p.Muted, circle, Ui.IconSize);

            double x = circle.Right + 12, w = Math.Max(0, width - Remove.FitWidth() - 8 - x);
            double nameHeight = Ui.Strong.LineHeight, statusHeight = Ui.Small.LineHeight;
            double y = Math.Round((body - nameHeight - statusHeight) / 2);
            Ui.DrawLine(g, DeviceName ?? "", Ui.Strong, p.Text, new Rect(x, y, w, nameHeight));
            Ui.DrawLine(g, status, Ui.Small, live ? p.Ok : p.Muted, new Rect(x, y + nameHeight, w, statusHeight));
            Ui.FillRect(g, p.Line, new Rect(0, body, width, 1));
        }
    }

    /// <summary>A labelled value the phone app asks for, with a button that copies it.</summary>
    sealed class AddressRow : PaintedPanel
    {
        public readonly FlatButton Copy = new FlatButton { Kind = ButtonKind.Ghost, Surface = Surface.Inset, Glyph = Glyph.Copy };
        string label = "";
        bool copied;

        public AddressRow()
        {
            Children.Add(Copy);
        }

        public string Value { get; private set; }

        public void Set(string labelText, string value, bool canCopy)
        {
            label = labelText;
            Value = value;
            Copy.IsVisible = canCopy;
            AutomationProperties.SetName(this, labelText + ": " + value);
            AutomationProperties.SetName(Copy, "Copy " + labelText);
            InvalidateVisual();
        }

        /// <summary>Shows a tick in place of the copy icon for a moment after copying.</summary>
        public bool Copied
        {
            get { return copied; }
            set
            {
                copied = value;
                Copy.Glyph = value ? Glyph.Check : Glyph.Copy;
                Copy.GlyphTone = value ? Tone.Ok : (Tone?)null;
            }
        }

        protected override Size MeasureOverride(Size available)
        {
            Copy.Measure(new Size(28, 28));
            return new Size(0, 34);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            const double size = 28;
            Copy.Arrange(new Rect(finalSize.Width - size - 3, Math.Round((finalSize.Height - size) / 2), size, size));
            return finalSize;
        }

        public override void Render(DrawingContext g)
        {
            var p = Palette.Current;
            double w = Bounds.Width, h = Bounds.Height;
            Ui.FillRound(g, p.Inset, new Rect(Bounds.Size), 6);
            const double labelWidth = 76, x = 12;
            Ui.DrawLine(g, label, Ui.Small, p.Muted, new Rect(x, 0, labelWidth, h));
            double valueLeft = x + labelWidth + 8;
            double valueRight = Copy.IsVisible ? w - 3 - 28 - 4 : w - 12;
            Ui.DrawLine(g, Value ?? "", Ui.Mono, p.Text, new Rect(valueLeft, 0, Math.Max(0, valueRight - valueLeft), h));
        }
    }
}
