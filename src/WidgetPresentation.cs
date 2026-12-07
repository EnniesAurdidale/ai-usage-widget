using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsageWidget
{
    public sealed class WindowPresentation
    {
        public int Transparency { get; set; }
        public string UiSize { get; set; }
        public string Arrangement { get; set; }
        public string Skin { get; set; }
        public string MascotAccount { get; set; }
        public string TrayAppearance { get; set; }
        public List<string> CardOrder { get; set; }
        public Dictionary<string, string> CardNames { get; set; }
        public List<string> HiddenCards { get; set; }

        public WindowPresentation()
        {
            CardOrder = new List<string>();
            CardNames = new Dictionary<string, string>();
            HiddenCards = new List<string>();
            Transparency = 15;
            UiSize = "medium";
            Arrangement = "auto";
            Skin = "default";
            MascotAccount = "auto";
            TrayAppearance = "bars";
        }
    }

    internal sealed partial class Widget
    {
        private const int Layered = 0x80000;
        private const int TransparentInput = 0x20;
        private const int MaximumTransparency = 75;
        private readonly WindowPresentation presentation = ReadPresentation();
        private int? opacityPreview;
        private bool overlay, clickThrough;

        private float UiScaleMultiplier
        {
            get { return presentation.UiSize == "small" ? .85f : presentation.UiSize == "large" ? 1.2f : 1; }
        }

        private static string OverlayPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "overlay.json"); }
        }

        private static string PresentationPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "window-display.json"); }
        }

        private static bool ReadOverlay()
        {
            try { return File.ReadAllText(OverlayPath, Storage.Utf8).Trim() == "true"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }

        private static WindowPresentation ReadPresentation()
        {
            try
            {
                var value = Json.Serializer().Deserialize<WindowPresentation>(File.ReadAllText(PresentationPath, Storage.Utf8));
                if (value == null) return new WindowPresentation();
                value.Transparency = Math.Max(0, Math.Min(MaximumTransparency, value.Transparency));
                if (value.UiSize != "small" && value.UiSize != "large") value.UiSize = "medium";
                if (value.Arrangement != "vertical" && value.Arrangement != "two") value.Arrangement = "auto";
                if (value.Skin != "sd") value.Skin = "default";
                if (string.IsNullOrWhiteSpace(value.MascotAccount)) value.MascotAccount = "auto";
                if (value.TrayAppearance != "character") value.TrayAppearance = "bars";
                value.CardOrder = (value.CardOrder ?? new List<string>())
                    .Where(key => !string.IsNullOrEmpty(key)).Distinct().ToList();
                value.HiddenCards = (value.HiddenCards ?? new List<string>())
                    .Where(key => !string.IsNullOrEmpty(key)).Distinct().ToList();
                value.CardNames = value.CardNames == null ? new Dictionary<string, string>() :
                    value.CardNames.Where(entry => !string.IsNullOrEmpty(entry.Key) && !string.IsNullOrWhiteSpace(entry.Value))
                        .ToDictionary(entry => entry.Key, entry => entry.Value.Trim());
                return value;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new WindowPresentation();
        }

        private bool SavePresentation()
        {
            try
            {
                Storage.Write(PresentationPath, Json.Serializer().Serialize(presentation));
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            MessageBox.Show(this, "화면 설정을 저장하지 못했습니다.", Program.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        private void SetUiSize(string value)
        {
            var previous = presentation.UiSize;
            if (value == previous) return;
            var width = SurfaceWidth;
            var height = SurfaceHeight;
            presentation.UiSize = value;
            if (!SavePresentation())
            {
                presentation.UiSize = previous;
                return;
            }
            scale = dpiScale * UiScaleMultiplier;
            ResizeForDisplay(width, height);
        }

        private void SetArrangement(string value)
        {
            var previous = presentation.Arrangement;
            if (value == previous) return;
            presentation.Arrangement = value;
            if (!SavePresentation())
            {
                presentation.Arrangement = previous;
                return;
            }
            ResetWindowSize();
        }

        private void SetSkin(string value)
        {
            var previous = presentation.Skin;
            if (value == previous || (value != "default" && value != "sd")) return;
            presentation.Skin = value;
            if (!SavePresentation())
            {
                presentation.Skin = previous;
                return;
            }
            ApplySkin();
        }

        private void SetMascotAccount(string key)
        {
            var previous = presentation.MascotAccount;
            if (key == previous || string.IsNullOrEmpty(key)) return;
            presentation.MascotAccount = key;
            if (!SavePresentation())
            {
                presentation.MascotAccount = previous;
                return;
            }
            mascotCelebrationUntil = DateTimeOffset.MinValue;
            mascotResetLabel = null;
            UpdateMascotUsage(DateTimeOffset.UtcNow);
            if (CharacterTray) RefreshTrayVisibility();
            Invalidate();
        }

        private void SetOverlay(bool enabled)
        {
            try
            {
                Storage.Write(OverlayPath, enabled ? "true" : "false");
                overlay = enabled;
                if (!enabled) clickThrough = false;
                ApplyOverlay();
                RefreshTrayVisibility();
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                MessageBox.Show(this, "상단 표시 설정을 저장하지 못했습니다.", Program.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SetClickThrough(bool enabled)
        {
            if ((enabled && !overlay) || clickThrough == enabled) return;
            clickThrough = enabled;
            if (enabled && !UpdateTray())
            {
                clickThrough = false;
                RefreshTrayVisibility();
                ShowTrayError();
                return;
            }
            ApplyOverlay();
            RefreshTrayVisibility();
        }

        private void ApplyOverlay()
        {
            TopMost = overlay;
            Opacity = overlay ? (100 - (opacityPreview ?? presentation.Transparency)) / 100d : 1;
            if (!IsHandleCreated) return;
            UpdateStyles();
            if (clickThrough && !SetLayeredWindowAttributes(Handle, 0, (byte)Math.Round(Opacity * 255), 2))
            {
                clickThrough = false;
                UpdateStyles();
                MessageBox.Show(this, "Windows에서 클릭 통과를 켜지 못했습니다.", Program.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                if (clickThrough && overlay) parameters.ExStyle |= Layered | TransparentInput;
                return parameters;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return clickThrough || base.ShowWithoutActivation; }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
    }
}
