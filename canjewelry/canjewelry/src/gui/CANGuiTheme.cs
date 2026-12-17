using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace canjewelry.src.gui
{
    /// <summary>
    /// The look of the mod's own windows: the vanilla dialog background under a dark warm tint,
    /// one thin gold line inside its edge, sunken panels under the text and gold-edged tabs.
    /// Drawn with Cairo, no textures. The theme stays dark, because vanilla draws links in the
    /// light button colour.
    /// </summary>
    public static class CANGuiTheme
    {
        // Palette (r, g, b).
        private static readonly double[] Tint = { 0.12, 0.06, 0.07 };
        private static readonly double[] Gold = { 0.86, 0.70, 0.36 };
        private static readonly double[] PanelFill = { 0.04, 0.02, 0.03 };

        public static readonly double[] TextColor = { 0.93, 0.89, 0.82, 1 };
        public static readonly double[] LabelColor = { 0.92, 0.80, 0.52, 1 };
        public static readonly double[] ActiveTextColor = { 1.0, 0.86, 0.56, 1 };
        public static readonly double[] IdleTextColor = { 0.80, 0.75, 0.68, 1 };

        /// <summary>Vtml colour of the selected entry in a list.</summary>
        public const string SelectedHex = "#FFD98A";

        public static CairoFont TextFont() => CairoFont.WhiteDetailText().WithColor(TextColor);
        public static CairoFont LabelFont() => CairoFont.WhiteDetailText().WithColor(LabelColor);
        public static CairoFont ButtonFont() => CairoFont.WhiteDetailText();

        /// <summary>Width (unscaled) a button needs for its label.</summary>
        public static double ButtonWidthFor(string text, CairoFont font, double padding = 16)
            => font.GetTextExtents(text ?? "").Width / RuntimeEnv.GUIScale + 2 * padding;

        /// <summary>In place of AddShadedDialogBG: the vanilla background with the theme over it.</summary>
        public static GuiComposer AddJewelDialogBG(this GuiComposer c, ElementBounds bg, bool withTitleBar = true)
        {
            return c.AddShadedDialogBG(bg, withTitleBar)
                .AddStaticCustomDraw(bg, (ctx, surface, b) => DrawDialog(ctx, b, withTitleBar));
        }

        /// <summary>A sunken panel; give it bounds a little larger than the text it lies under.</summary>
        public static GuiComposer AddJewelPanel(this GuiComposer c, ElementBounds bounds)
            => c.AddStaticCustomDraw(bounds, (ctx, surface, b) => DrawPanel(ctx, b));

        /// <summary>A thin gold line fading out at both ends, drawn through the middle of the bounds.</summary>
        public static GuiComposer AddJewelDivider(this GuiComposer c, ElementBounds bounds)
            => c.AddStaticCustomDraw(bounds, (ctx, surface, b) => DrawDivider(ctx, b));

        /// <summary>A gold "?" badge; hovering it shows the text.</summary>
        public static GuiComposer AddJewelHelp(this GuiComposer c, string text, ElementBounds bounds, int width = 380)
        {
            return c.AddStaticCustomDraw(bounds, (ctx, surface, b) => DrawHelp(ctx, b))
                .AddHoverText(text, CairoFont.WhiteSmallText(), width, bounds);
        }

        public static GuiComposer AddJewelButton(this GuiComposer c, string text, bool active, Action onClick,
            ElementBounds bounds, bool tab = false)
        {
            if (!c.Composed) c.AddInteractiveElement(new GuiElementJewelButton(c.Api, text, ButtonFont(), active, tab, onClick, bounds));
            return c;
        }

        // ── buttons ──────────────────────────────────────────────────────────────

        /// <summary>The outline of a button: a pill, or a tab with rounded top corners and a flat bottom.</summary>
        public static void ButtonPath(Context ctx, double x, double y, double w, double h, bool tab)
        {
            if (!tab)
            {
                GuiElement.RoundRectangle(ctx, x, y, w, h, Math.Min(h / 2, GuiElement.scaled(10)));
                return;
            }
            double r = Math.Min(h / 2, GuiElement.scaled(5));
            ctx.NewPath();
            ctx.MoveTo(x, y + h);
            ctx.LineTo(x, y + r);
            ctx.Arc(x + r, y + r, r, Math.PI, 1.5 * Math.PI);
            ctx.LineTo(x + w - r, y);
            ctx.Arc(x + w - r, y + r, r, 1.5 * Math.PI, 2 * Math.PI);
            ctx.LineTo(x + w, y + h);
            ctx.ClosePath();
        }

        public static void DrawButton(Context ctx, double x, double y, double w, double h, bool active, bool tab)
        {
            ctx.Save();
            ButtonPath(ctx, x, y, w, h, tab);
            if (active) ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], 0.18);
            else ctx.SetSourceRGBA(PanelFill[0], PanelFill[1], PanelFill[2], 0.45);
            ctx.FillPreserve();
            ctx.LineWidth = GuiElement.scaled(1);
            ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], active ? 0.8 : 0.3);
            ctx.Stroke();
            ctx.Restore();
        }

        // ── drawing ──────────────────────────────────────────────────────────────

        private static void DrawDialog(Context ctx, ElementBounds b, bool withTitleBar)
        {
            double top = withTitleBar ? GuiElement.scaled(GuiStyle.TitleBarHeight) : 0;
            double x = b.bgDrawX, y = b.bgDrawY + top, w = b.OuterWidth, h = b.OuterHeight - top - 1;
            if (w <= 0 || h <= 0) return;

            ctx.Save();
            GuiElement.RoundRectangle(ctx, x, y, w, h, GuiStyle.DialogBGRadius);
            using (var grad = new LinearGradient(x, y, x, y + h))
            {
                grad.AddColorStop(0, new Color(Tint[0], Tint[1], Tint[2], 0.45));
                grad.AddColorStop(1, new Color(Tint[0], Tint[1], Tint[2], 0.65));
                ctx.SetSource(grad);
                ctx.Fill();
            }

            double inset = GuiElement.scaled(4);
            ctx.LineWidth = GuiElement.scaled(1);
            ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], 0.35);
            GuiElement.RoundRectangle(ctx, x + inset, y + inset, w - 2 * inset, h - 2 * inset, GuiElement.scaled(2));
            ctx.Stroke();
            ctx.Restore();
        }

        private static void DrawPanel(Context ctx, ElementBounds b)
        {
            double x = b.bgDrawX, y = b.bgDrawY, w = b.OuterWidth, h = b.OuterHeight;
            if (w <= 0 || h <= 0) return;
            ctx.Save();
            GuiElement.RoundRectangle(ctx, x, y, w, h, GuiElement.scaled(3));
            ctx.SetSourceRGBA(PanelFill[0], PanelFill[1], PanelFill[2], 0.5);
            ctx.FillPreserve();
            ctx.LineWidth = GuiElement.scaled(1);
            ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], 0.25);
            ctx.Stroke();
            // Shadow on the top edge: the panel looks pressed in.
            ctx.LineWidth = GuiElement.scaled(2);
            ctx.SetSourceRGBA(0, 0, 0, 0.35);
            ctx.MoveTo(x + GuiElement.scaled(3), y + GuiElement.scaled(1.5));
            ctx.LineTo(x + w - GuiElement.scaled(3), y + GuiElement.scaled(1.5));
            ctx.Stroke();
            ctx.Restore();
        }

        private static void DrawDivider(Context ctx, ElementBounds b)
        {
            double x = b.bgDrawX, w = b.OuterWidth, cy = b.bgDrawY + b.OuterHeight / 2;
            if (w <= 0) return;
            ctx.Save();
            using (var grad = new LinearGradient(x, cy, x + w, cy))
            {
                grad.AddColorStop(0, new Color(Gold[0], Gold[1], Gold[2], 0));
                grad.AddColorStop(0.1, new Color(Gold[0], Gold[1], Gold[2], 0.5));
                grad.AddColorStop(0.9, new Color(Gold[0], Gold[1], Gold[2], 0.5));
                grad.AddColorStop(1, new Color(Gold[0], Gold[1], Gold[2], 0));
                ctx.SetSource(grad);
                ctx.LineWidth = GuiElement.scaled(1);
                ctx.MoveTo(x, cy);
                ctx.LineTo(x + w, cy);
                ctx.Stroke();
            }
            ctx.Restore();
        }

        private static void DrawHelp(Context ctx, ElementBounds b)
        {
            double r = Math.Min(b.OuterWidth, b.OuterHeight) / 2 - 1;
            if (r <= 0) return;
            double cx = b.bgDrawX + b.OuterWidth / 2, cy = b.bgDrawY + b.OuterHeight / 2;
            ctx.Save();
            ctx.NewPath();
            ctx.Arc(cx, cy, r, 0, 2 * Math.PI);
            ctx.SetSourceRGBA(PanelFill[0], PanelFill[1], PanelFill[2], 0.6);
            ctx.FillPreserve();
            ctx.LineWidth = GuiElement.scaled(1);
            ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], 0.6);
            ctx.Stroke();
            CairoFont f = CairoFont.WhiteSmallText();
            f.SetupContext(ctx);
            ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], 0.9);
            TextExtents ext = ctx.TextExtents("?");
            ctx.MoveTo(cx - ext.Width / 2 - ext.XBearing, cy - ext.Height / 2 - ext.YBearing);
            ctx.ShowText("?");
            ctx.Restore();
        }
    }

    /// <summary>
    /// A button in the jewellery theme: a pill, or a tab with a flat bottom that stands on the
    /// divider. The active one is lit gold and does nothing when clicked.
    /// </summary>
    public class GuiElementJewelButton : GuiElement
    {
        private readonly string text;
        private readonly CairoFont font;
        private readonly bool active;
        private readonly bool tab;
        private readonly Action onClick;
        private LoadedTexture hover;

        public GuiElementJewelButton(ICoreClientAPI capi, string text, CairoFont font, bool active, bool tab,
            Action onClick, ElementBounds bounds) : base(capi, bounds)
        {
            this.text = text ?? "";
            this.font = font;
            this.active = active;
            this.tab = tab;
            this.onClick = onClick;
            hover = new LoadedTexture(capi);
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            double x = Bounds.drawX, y = Bounds.drawY, w = Bounds.OuterWidth, h = Bounds.OuterHeight;
            CANGuiTheme.DrawButton(ctx, x, y, w, h, active, tab);

            font.SetupContext(ctx);
            double[] color = active ? CANGuiTheme.ActiveTextColor : CANGuiTheme.IdleTextColor;
            ctx.SetSourceRGBA(color[0], color[1], color[2], color[3]);
            TextExtents ext = font.GetTextExtents(text);
            FontExtents fe = ctx.FontExtents;
            ctx.MoveTo(x + (w - ext.Width) / 2, y + h / 2 + (fe.Ascent - fe.Descent) / 2);
            ctx.ShowText(text);

            // Hover overlay, drawn over the button while the mouse is on it.
            var hs = new ImageSurface(Format.Argb32, Math.Max(1, (int)w), Math.Max(1, (int)h));
            Context hc = genContext(hs);
            CANGuiTheme.ButtonPath(hc, 0, 0, w, h, tab);
            hc.SetSourceRGBA(1, 0.92, 0.7, 0.10);
            hc.Fill();
            generateTexture(hs, ref hover);
            hc.Dispose();
            hs.Dispose();
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (active || hover.TextureId == 0) return;
            if (!IsPositionInside(api.Input.MouseX, api.Input.MouseY)) return;
            api.Render.Render2DTexturePremultipliedAlpha(hover.TextureId, Bounds.renderX, Bounds.renderY,
                Bounds.OuterWidth, Bounds.OuterHeight);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            args.Handled = true;
            if (active) return;
            api.Gui.PlaySound("menubutton");
            onClick?.Invoke();
        }

        public override void Dispose()
        {
            base.Dispose();
            hover?.Dispose();
        }
    }
}
