using Vintagestory.API.Client;

namespace Walkman
{
    /// <summary>
    /// Small box at the top of the screen: your own song while the Walkman is held, and the song of a player you look at.
    /// Recomposed only when the number of lines changes; the text itself is updated in place.
    /// </summary>
    public class HudWalkman : HudElement
    {
        private int composedLines = -1;

        public HudWalkman(ICoreClientAPI capi) : base(capi) { }

        public override string ToggleKeyCombinationCode => null;
        public override bool Focusable => false;

        public void SetLines(string mine, string other)
        {
            string text = mine == null ? other : other == null ? mine : mine + "\n" + other;
            int lines = mine != null && other != null ? 2 : 1;
            if (lines != composedLines) Compose(lines);
            SingleComposer.GetDynamicText("text").SetNewText(text);
            if (!IsOpened()) TryOpen();
        }

        private void Compose(int lines)
        {
            composedLines = lines;
            CairoFont font = CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Center);
            ElementBounds textBounds = ElementBounds.Fixed(0, 0, 460, 22 * lines);
            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(6);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(textBounds);
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterTop)
                .WithFixedAlignmentOffset(0, 12);
            SingleComposer?.Dispose();
            SingleComposer = capi.Gui.CreateCompo("walkmanhud", dialog)
                .AddShadedDialogBG(bg, false)
                .BeginChildElements(bg)
                    .AddDynamicText("", font, textBounds, "text")
                .EndChildElements()
                .Compose();
        }
    }
}
