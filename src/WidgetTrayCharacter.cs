using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private enum TrayFace { Ahead, Left, Right }

        private readonly System.Windows.Forms.Timer trayCharacterTimer = new System.Windows.Forms.Timer();
        private int trayCharacterStep;
        private bool trayCelebrating;
        private bool CharacterTray { get { return presentation.TrayAppearance == "character"; } }

        private static readonly TrayCharacterFrame[] TrayCharacterFrames =
        {
            new TrayCharacterFrame(TrayFace.Ahead, 4200),
            new TrayCharacterFrame(TrayFace.Left, 390),
            new TrayCharacterFrame(TrayFace.Ahead, 120),
            new TrayCharacterFrame(TrayFace.Right, 390),
            new TrayCharacterFrame(TrayFace.Left, 290),
            new TrayCharacterFrame(TrayFace.Right, 290)
        };

        private struct TrayCharacterFrame
        {
            internal readonly TrayFace Face;
            internal readonly int Milliseconds;

            internal TrayCharacterFrame(TrayFace face, int milliseconds)
            {
                Face = face;
                Milliseconds = milliseconds;
            }
        }

        private const int TrayCharacterSize = 16;
        private static readonly string[] TrayFacePixels =
        {
            "................",
            ".....OOOOOO.....",
            "...OOLLhhhOOO...",
            "..OLLLLhhhLhHO..",
            ".OLLLhhLLhMhHHO.",
            ".OhLhhhLLhMMmHO.",
            ".OhhhShLhhhMhhO.",
            ".OhhSSShhhSShhO.",
            ".OhhSEESSEEShHO.",
            ".OHhSWESSWEShHO.",
            ".OHhBSSSSSSBhHO.",
            "..OHhSSppSShHO..",
            "..OHhOsSSsOhHO..",
            "...OOOhhhhOOO...",
            ".....OLLmLO.....",
            ".....OOOOOO.....",
        };

        private static readonly Dictionary<char, Color> TrayFaceColors = new Dictionary<char, Color>
        {
            { 'O', Color.FromArgb(53, 35, 78) },   { 'H', Color.FromArgb(119, 80, 176) },
            { 'h', Color.FromArgb(174, 134, 240) }, { 'L', Color.FromArgb(216, 193, 255) },
            { 'S', Color.FromArgb(255, 223, 201) }, { 's', Color.FromArgb(233, 173, 170) },
            { 'E', Color.FromArgb(73, 42, 100) },   { 'W', Color.FromArgb(255, 245, 234) },
            { 'M', Color.FromArgb(166, 255, 224) }, { 'm', Color.FromArgb(97, 210, 171) },
            { 'B', Color.FromArgb(245, 154, 187) }, { 'p', Color.FromArgb(168, 88, 117) }
        };

        private void SetTrayAppearance(string requested)
        {
            var previous = presentation.TrayAppearance;
            if (requested == previous || (requested != "bars" && requested != "character")) return;
            presentation.TrayAppearance = requested;
            if (!SavePresentation())
            {
                presentation.TrayAppearance = previous;
                return;
            }
            trayCharacterTimer.Stop();
            trayCharacterStep = 0;
            trayCelebrating = false;
            if (ShouldShowTray && !UpdateTray())
            {
                RestoreTrayControl();
                ShowTrayError();
            }
        }

        private void ScheduleTrayCharacter(DateTimeOffset now, MascotMood mood)
        {
            if (!CharacterTray || !trayRegistered || closing)
            {
                trayCharacterTimer.Stop();
                return;
            }
            if (mood == MascotMood.Reset)
            {
                trayCelebrating = true;
                trayCharacterStep = 0;
                trayCharacterTimer.Stop();
                trayCharacterTimer.Interval = Math.Max(1, (int)Math.Ceiling((mascotCelebrationUntil - now).TotalMilliseconds));
                trayCharacterTimer.Start();
                return;
            }
            if (trayCelebrating)
            {
                trayCelebrating = false;
                trayCharacterTimer.Stop();
            }
            if (trayCharacterTimer.Enabled) return;
            trayCharacterTimer.Interval = TrayCharacterFrames[trayCharacterStep].Milliseconds;
            trayCharacterTimer.Start();
        }

        private void AdvanceTrayCharacter()
        {
            trayCharacterTimer.Stop();
            if (!CharacterTray || !trayRegistered || closing || !ShouldShowTray) return;
            if (!trayCelebrating) trayCharacterStep = (trayCharacterStep + 1) % TrayCharacterFrames.Length;
            UpdateTray();
        }

        private static Icon MakeTrayCharacterIcon(int size, TrayFace face, MascotMood mood)
        {
            using (var bitmap = MakeTrayCharacterBitmap(size, face, mood)) return CopyTrayIcon(bitmap);
        }

        private static Bitmap MakeTrayCharacterBitmap(int size, TrayFace face, MascotMood mood)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var pixel = CharacterPixel(x * TrayCharacterSize / size, y * TrayCharacterSize / size, face, mood);
                    Color color;
                    if (TrayFaceColors.TryGetValue(pixel, out color)) bitmap.SetPixel(x, y, color);
                }
            return bitmap;
        }

        private static char CharacterPixel(int x, int y, TrayFace face, MascotMood mood)
        {
            if (mood == MascotMood.Focused && y == 7 && (x == 5 || x == 10)) return 'H';
            if (mood != MascotMood.Relaxed)
            {
                if (y == 11 && x >= 6 && x <= 9) return x == 6 || x == 9 ? 'p' : 'S';
                if (y == 12 && (x == 7 || x == 8)) return 'p';
            }
            if ((mood == MascotMood.Reset || face != TrayFace.Ahead) && (y == 8 || y == 9))
            {
                var eye = x >= 9 ? x - 9 : x - 4;
                if (eye >= 0 && eye < 3)
                {
                    if (mood == MascotMood.Reset) return (y == 8 ? "SES" : "ESE")[eye];
                    if (face == TrayFace.Left) return (y == 8 ? "EES" : "EWW")[eye];
                    return (y == 8 ? "SEE" : "WWE")[eye];
                }
            }
            return TrayFacePixels[y][x];
        }
    }
}
