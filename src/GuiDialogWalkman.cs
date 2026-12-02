using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Walkman
{
    /// <summary>
    /// The Walkman's menu (sneak + right-click, or Keypad 0): song, progress, transport buttons, volume, like/shuffle/repeat,
    /// play a link or search, sharing and HUD switches, and the app address with the Connect button.
    /// </summary>
    public class GuiDialogWalkman : GuiDialog
    {
        private readonly WalkmanClient wm;
        private long tickId;
        private long userVolumeUntilMs;
        private int sliderShows = -1;
        private bool composed;

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;

        private const double W = 440;

        public GuiDialogWalkman(ICoreClientAPI capi, WalkmanClient wm) : base(capi)
        {
            this.wm = wm;
        }

        private void Compose()
        {
            CairoFont small = CairoFont.WhiteSmallText();
            CairoFont detail = CairoFont.WhiteDetailText();
            CairoFont titleFont = CairoFont.WhiteMediumText();

            double y = 30;
            ElementBounds statusB = ElementBounds.Fixed(0, y, W, 20); y += 26;
            ElementBounds titleB = ElementBounds.Fixed(0, y, W, 26); y += 28;
            ElementBounds artistB = ElementBounds.Fixed(0, y, W, 20); y += 28;
            ElementBounds barB = ElementBounds.Fixed(0, y, W, 10); y += 14;
            ElementBounds timeB = ElementBounds.Fixed(0, y, W, 18); y += 26;

            double bw = (W - 4 * 6) / 5;
            ElementBounds[] transport = new ElementBounds[5];
            for (int i = 0; i < 5; i++) transport[i] = ElementBounds.Fixed(i * (bw + 6), y, bw, 28);
            y += 40;

            ElementBounds volLabelB = ElementBounds.Fixed(0, y + 4, 70, 20);
            ElementBounds volSliderB = ElementBounds.Fixed(75, y, W - 75 - 86, 26);
            ElementBounds muteB = ElementBounds.Fixed(W - 80, y, 80, 28);
            y += 40;

            double bw4 = (W - 3 * 6) / 4;
            ElementBounds[] extras = new ElementBounds[4];
            for (int i = 0; i < 4; i++) extras[i] = ElementBounds.Fixed(i * (bw4 + 6), y, bw4, 28);
            y += 34;
            ElementBounds statesB = ElementBounds.Fixed(0, y, W, 18); y += 30;

            ElementBounds playLabelB = ElementBounds.Fixed(0, y, W, 18); y += 22;
            ElementBounds playInputB = ElementBounds.Fixed(0, y, W - 2 * 76, 30);
            ElementBounds playBtnB = ElementBounds.Fixed(W - 2 * 76 + 6, y, 70, 30);
            ElementBounds queueBtnB = ElementBounds.Fixed(W - 70, y, 70, 30);
            y += 38;
            ElementBounds msgB = ElementBounds.Fixed(0, y, W, 18); y += 30;

            ElementBounds shareSwB = ElementBounds.Fixed(0, y, 30, 30);
            ElementBounds shareLabelB = ElementBounds.Fixed(40, y + 6, W - 40, 20); y += 36;
            ElementBounds hudSwB = ElementBounds.Fixed(0, y, 30, 30);
            ElementBounds hudLabelB = ElementBounds.Fixed(40, y + 6, W - 40, 20); y += 36;
            ElementBounds hudAlwaysSwB = ElementBounds.Fixed(0, y, 30, 30);
            ElementBounds hudAlwaysLabelB = ElementBounds.Fixed(40, y + 6, W - 40, 20); y += 42;

            ElementBounds addrLabelB = ElementBounds.Fixed(0, y, W, 18); y += 22;
            ElementBounds hostB = ElementBounds.Fixed(0, y, 200, 30);
            ElementBounds portB = ElementBounds.Fixed(206, y, 80, 30);
            ElementBounds connectB = ElementBounds.Fixed(W - 140, y, 140, 30);
            y += 38;
            ElementBounds helpB = ElementBounds.Fixed(0, y, W, 60);

            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(statusB, helpB);
            ElementBounds dialogB = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            SingleComposer?.Dispose();
            SingleComposer = capi.Gui.CreateCompo("walkmanmenu", dialogB)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(Lang.Get("walkman:gui-title"), () => TryClose())
                .BeginChildElements(bg)
                    .AddDynamicText("", detail, statusB, "status")
                    .AddDynamicText("", titleFont, titleB, "title")
                    .AddDynamicText("", small, artistB, "artist")
                    .AddStatbar(barB, new double[] { 0.86, 0.36, 0.30, 1 }, "progress")
                    .AddDynamicText("", detail.Clone().WithOrientation(EnumTextOrientation.Right), timeB, "time")
                    .AddSmallButton(Lang.Get("walkman:btn-prev"), () => { wm.Previous(); return true; }, transport[0])
                    .AddSmallButton(Lang.Get("walkman:btn-back10"), () => { wm.SeekBy(-10); return true; }, transport[1])
                    .AddSmallButton(Lang.Get("walkman:btn-playpause"), () => { wm.TogglePlay(); return true; }, transport[2])
                    .AddSmallButton(Lang.Get("walkman:btn-fwd10"), () => { wm.SeekBy(10); return true; }, transport[3])
                    .AddSmallButton(Lang.Get("walkman:btn-next"), () => { wm.Next(); return true; }, transport[4])
                    .AddStaticText(Lang.Get("walkman:gui-volume"), small, volLabelB)
                    .AddSlider(OnVolume, volSliderB, "volume")
                    .AddSmallButton(Lang.Get("walkman:btn-mute"), () => { wm.ToggleMute(); return true; }, muteB)
                    .AddSmallButton(Lang.Get("walkman:btn-like"), () => { wm.ToggleLike(); return true; }, extras[0])
                    .AddSmallButton(Lang.Get("walkman:btn-dislike"), () => { wm.ToggleDislike(); return true; }, extras[1])
                    .AddSmallButton(Lang.Get("walkman:btn-shuffle"), () => { wm.ToggleShuffle(); return true; }, extras[2])
                    .AddSmallButton(Lang.Get("walkman:btn-repeat"), () => { wm.SwitchRepeat(); return true; }, extras[3])
                    .AddDynamicText("", detail, statesB, "states")
                    .AddStaticText(Lang.Get("walkman:gui-play-label"), detail, playLabelB)
                    .AddTextInput(playInputB, _ => { }, small, "playtext")
                    .AddSmallButton(Lang.Get("walkman:btn-play"), () => OnPlayText(false), playBtnB)
                    .AddSmallButton(Lang.Get("walkman:btn-queue"), () => OnPlayText(true), queueBtnB)
                    .AddDynamicText("", detail, msgB, "message")
                    .AddSwitch(on => wm.SetSharing(on), shareSwB, "share")
                    .AddStaticText(Lang.Get("walkman:gui-share"), small, shareLabelB)
                    .AddSwitch(on => { wm.Config.ShowHudWhenHeld = on; wm.SaveConfig(); }, hudSwB, "hud")
                    .AddStaticText(Lang.Get("walkman:gui-hud"), small, hudLabelB)
                    .AddSwitch(on => { wm.Config.ShowHudAlways = on; wm.SaveConfig(); }, hudAlwaysSwB, "hudalways")
                    .AddStaticText(Lang.Get("walkman:gui-hud-always"), small, hudAlwaysLabelB)
                    .AddStaticText(Lang.Get("walkman:gui-address"), detail, addrLabelB)
                    .AddTextInput(hostB, _ => { }, small, "host")
                    .AddNumberInput(portB, _ => { }, small, "port")
                    .AddSmallButton(Lang.Get("walkman:btn-connect"), OnConnect, connectB)
                    .AddStaticText(Lang.Get("walkman:gui-help"), detail, helpB)
                .EndChildElements()
                .Compose();

            sliderShows = Math.Max(0, wm.Volume);
            SingleComposer.GetSlider("volume").SetValues(sliderShows, 0, 100, 1, "%");
            SingleComposer.GetSwitch("share").SetValue(wm.Config.ShareNowPlaying);
            SingleComposer.GetSwitch("hud").SetValue(wm.Config.ShowHudWhenHeld);
            SingleComposer.GetSwitch("hudalways").SetValue(wm.Config.ShowHudAlways);
            SingleComposer.GetTextInput("host").SetValue(wm.Config.Host);
            SingleComposer.GetNumberInput("port").SetValue(wm.Config.Port.ToString());
            composed = true;
            Refresh();
        }

        private bool OnVolume(int v)
        {
            userVolumeUntilMs = capi.ElapsedMilliseconds + 2000;
            sliderShows = v;
            wm.SetVolume(v);
            return true;
        }

        private bool OnPlayText(bool queue)
        {
            var input = SingleComposer.GetTextInput("playtext");
            string text = input.GetText();
            if (string.IsNullOrWhiteSpace(text)) return true;
            wm.PlayFromText(text, queue);
            input.SetValue("");
            return true;
        }

        private bool OnConnect()
        {
            string host = SingleComposer.GetTextInput("host").GetText();
            int port = (int)SingleComposer.GetNumberInput("port").GetValue();
            wm.Connect(host, port);
            return true;
        }

        /// <summary>Updates every dynamic part from the client's state (no recompose).</summary>
        public void Refresh()
        {
            if (!composed || SingleComposer == null) return;
            SongInfo s = wm.Status == YtmStatus.Connected ? wm.Song : null;
            SingleComposer.GetDynamicText("status").SetNewText(wm.Connecting ? Lang.Get("walkman:msg-connecting") : wm.StatusText());
            SingleComposer.GetDynamicText("title").SetNewText(s == null ? "" : NowPlaying.Clean(s.Title, 34));
            string artist = s == null ? "" : NowPlaying.Clean(s.Artist, 40)
                + (string.IsNullOrEmpty(s.Album) ? "" : " - " + NowPlaying.Clean(s.Album, 20));
            SingleComposer.GetDynamicText("artist").SetNewText(artist);
            double dur = s?.Duration ?? 0;
            SingleComposer.GetStatbar("progress").SetValues((float)(dur > 0 ? wm.ElapsedNow : 0), 0, (float)Math.Max(1, dur));
            SingleComposer.GetDynamicText("time").SetNewText(s == null ? "" :
                (s.IsPaused ? Lang.Get("walkman:gui-paused") + "   " : "")
                + YtmJson.FormatTime(wm.ElapsedNow) + " / " + YtmJson.FormatTime(dur));

            if (wm.Volume >= 0 && wm.Volume != sliderShows && capi.ElapsedMilliseconds > userVolumeUntilMs)
            {
                sliderShows = wm.Volume;
                SingleComposer.GetSlider("volume").SetValues(wm.Volume, 0, 100, 1, "%");
            }

            SingleComposer.GetDynamicText("states").SetNewText(s == null ? "" : StatesLine());
            SingleComposer.GetDynamicText("message").SetNewText(wm.Message ?? "");
        }

        private string StatesLine()
        {
            string like = wm.Like == "LIKE" ? Lang.Get("walkman:state-liked") : wm.Like == "DISLIKE" ? Lang.Get("walkman:state-disliked") : null;
            string shuffle = wm.Shuffle == true ? Lang.Get("walkman:state-shuffle-on") : wm.Shuffle == false ? Lang.Get("walkman:state-shuffle-off") : null;
            string repeat = wm.Repeat == "ALL" ? Lang.Get("walkman:state-repeat-all") : wm.Repeat == "ONE" ? Lang.Get("walkman:state-repeat-one")
                : wm.Repeat == "NONE" ? Lang.Get("walkman:state-repeat-off") : null;
            string mute = wm.Muted ? Lang.Get("walkman:state-muted") : null;
            string r = "";
            foreach (string part in new[] { like, shuffle, repeat, mute })
                if (part != null) r += (r.Length > 0 ? " • " : "") + part;
            return r;
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            Compose();
            wm.Changed += Refresh;
            tickId = capi.Event.RegisterGameTickListener(_ => Refresh(), 500);
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            wm.Changed -= Refresh;
            if (tickId != 0) capi.Event.UnregisterGameTickListener(tickId);
            tickId = 0;
        }
    }
}
