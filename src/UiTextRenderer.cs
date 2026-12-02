using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Imp2Net.Graphics;
using Rect = Imp2Net.WindowedMapBridge.Rect;

namespace Imp2Net
{
    internal static class UiTextRenderer
    {
        const int Width = 800, Height = 600;
        const uint Copy = 0x00cc0020, CalculateRect = 0x400, ModifyString = 0x10000, NoClip = 0x100;
        const int PixelMask = 0xf8f8f8;
        const int MaximumRuns = 512, MaximumPixels = Width * Height * 2;

        [StructLayout(LayoutKind.Sequential)]
        struct DibHeader
        {
            public int Size, Width, Height;
            public short Planes, Depth;
            public int Compression, ImageSize, XPels, YPels, Colors, Important;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DibSection
        {
            public int Type, Width, Height, Stride;
            public short Planes, Depth;
            public IntPtr Pixels;
            public DibHeader Header;
            public int Red, Green, Blue;
            public IntPtr Section;
            public int Offset;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct LogFont
        {
            public int Height, Width, Escapement, Orientation, Weight;
            public byte Italic, Underline, StrikeOut, CharacterSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Face;
        }

        sealed class Run
        {
            public Rect Rect, Clip, Bounds;
            public byte[] Text;
            public uint Format, Color, Background;
            public int BackgroundMode;
            public LogFont Font;
            public short[] Before, After;
        }

        sealed class EditFont
        {
            public double Scale;
            public IntPtr Original, Scaled;
        }

        static readonly int DibSectionSize = Marshal.SizeOf(typeof(DibSection));
        static readonly int LogFontSize = Marshal.SizeOf(typeof(LogFont));
        static readonly short[] beforeText = new short[Width * Height], afterText = new short[Width * Height];
        static readonly LinkedList<Run> captured = new LinkedList<Run>();
        static readonly List<Run> visible = new List<Run>();
        static readonly Dictionary<LogFont, IntPtr> fonts = new Dictionary<LogFont, IntPtr>();
        static readonly Dictionary<IntPtr, EditFont> editFonts = new Dictionary<IntPtr, EditFont>();
        static readonly EditSubclass editSubclass = SubclassEdit;
        static readonly int[] frame = new int[Width * Height];
        static int retainedPixels;
        static IntPtr cleanDc, cleanBitmap, cleanPrevious, cleanPixels;
        static bool dirty = true;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate int DrawTextHook(IntPtr dc, IntPtr text, int count, IntPtr rect, uint format);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate IntPtr EditSubclass(IntPtr window, uint message, IntPtr wp, IntPtr lp, UIntPtr id, UIntPtr data);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern int DrawTextA(IntPtr dc, IntPtr text, int count, IntPtr rect, uint format);
        [DllImport("user32.dll", EntryPoint = "DrawTextA", ExactSpelling = true)]
        static extern int ReplayText(IntPtr dc, byte[] text, int count, ref Rect rect, uint format);
        [DllImport("gdi32.dll")] static extern IntPtr GetCurrentObject(IntPtr dc, uint kind);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectA")] static extern int GetDib(IntPtr bitmap, int size, out DibSection dib);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectA")] static extern int GetFont(IntPtr font, int size, out LogFont logFont);
        [DllImport("gdi32.dll", CharSet = CharSet.Ansi)] static extern IntPtr CreateFontIndirectA(ref LogFont font);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int index);
        [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr window, EditSubclass callback, UIntPtr id, UIntPtr data);
        [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(IntPtr window, EditSubclass callback, UIntPtr id);
        [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", ExactSpelling = true)] static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wp, IntPtr lp);
        [DllImport("gdi32.dll")] static extern int GetClipBox(IntPtr dc, out Rect rect);
        [DllImport("gdi32.dll")] static extern int GetMapMode(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GetViewportOrgEx(IntPtr dc, out WindowedMapBridge.Point point);
        [DllImport("gdi32.dll")] static extern bool GetWindowOrgEx(IntPtr dc, out WindowedMapBridge.Point point);
        [DllImport("gdi32.dll")] static extern int GetBkMode(IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetBkColor(IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetTextColor(IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern uint SetBkColor(IntPtr dc, uint color);
        [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr dc, uint color);
        [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr dc, int saved);
        [DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr dc, int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref DibHeader info, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dc, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint rop);

        internal static void Invalidate() { dirty = true; }

        internal static void ResizeEditFont(IntPtr window, double scale)
        {
            EditFont edit;
            if (!editFonts.TryGetValue(window, out edit))
            {
                if (!SetWindowSubclass(window, editSubclass, UIntPtr.Zero, UIntPtr.Zero)) return;
                edit = new EditFont { Original = SendMessageW(window, 0x31, IntPtr.Zero, IntPtr.Zero) };
                editFonts.Add(window, edit);
            }
            if (edit.Scale == scale) return;
            edit.Scale = scale;
            SendMessageW(window, 0x30, edit.Original, new IntPtr(1));
        }

        static IntPtr SubclassEdit(IntPtr window, uint message, IntPtr wp, IntPtr lp, UIntPtr id, UIntPtr data)
        {
            EditFont edit;
            if (!editFonts.TryGetValue(window, out edit)) return DefSubclassProc(window, message, wp, lp);
            if (message == 0x30) // WM_SETFONT
            {
                if (wp != IntPtr.Zero && wp == edit.Scaled) wp = edit.Original;
                edit.Original = wp;
                IntPtr old = edit.Scaled;
                IntPtr source = wp == IntPtr.Zero ? GetStockObject(13) : wp; // SYSTEM_FONT
                LogFont definition;
                edit.Scaled = IntPtr.Zero;
                if (edit.Scale > 1 && GetFont(source, LogFontSize, out definition) == LogFontSize)
                {
                    definition = ScaleFont(definition, edit.Scale, edit.Scale);
                    edit.Scaled = CreateFontIndirectA(ref definition);
                }
                IntPtr result = DefSubclassProc(window, message, edit.Scaled == IntPtr.Zero ? wp : edit.Scaled, lp);
                if (old != IntPtr.Zero) DeleteObject(old);
                return result;
            }
            if (message == 0x82) // WM_NCDESTROY
            {
                RemoveWindowSubclass(window, editSubclass, id);
                editFonts.Remove(window);
                IntPtr result = DefSubclassProc(window, message, wp, lp);
                if (edit.Scaled != IntPtr.Zero) DeleteObject(edit.Scaled);
                return result;
            }
            return DefSubclassProc(window, message, wp, lp);
        }

        internal static void Release()
        {
            if (cleanDc != IntPtr.Zero)
            {
                SelectObject(cleanDc, cleanPrevious);
                DeleteObject(cleanBitmap);
                DeleteDC(cleanDc);
                cleanDc = cleanBitmap = cleanPrevious = cleanPixels = IntPtr.Zero;
            }
            ClearFonts();
            captured.Clear();
            visible.Clear();
            retainedPixels = 0;
            Invalidate();
        }

        internal static int Capture(IntPtr dc, IntPtr text, int count, IntPtr rect, uint format)
        {
            if (WindowedMapBridge.InsideMapDraw || (format & (CalculateRect | ModifyString)) != 0 ||
                count < -1 || count == 0 || count > 16384 || text == IntPtr.Zero || rect == IntPtr.Zero)
                return DrawTextA(dc, text, count, rect, format);

            bool smooth = WindowedMapBridge.ClientWidth > Width || WindowedMapBridge.ClientHeight > Height;
            LogFont font;
            if (GetFont(GetCurrentObject(dc, 6), LogFontSize, out font) != LogFontSize)
                return DrawTextA(dc, text, count, rect, format);
            DibSection dib;
            Rect clip;
            WindowedMapBridge.Point origin, windowOrigin;
            if (GetDib(GetCurrentObject(dc, 7), DibSectionSize, out dib) != DibSectionSize ||
                dib.Width != Width || dib.Height != Height || dib.Depth != 16 || dib.Pixels == IntPtr.Zero ||
                Math.Abs(dib.Header.Height) != Height || dib.Stride < Width * 2 ||
                (dib.Header.Compression != 0 && (dib.Header.Compression != 3 ||
                    dib.Red != 0x7c00 || dib.Green != 0x03e0 || dib.Blue != 0x001f)) ||
                GetMapMode(dc) != 1 || !GetViewportOrgEx(dc, out origin) || !GetWindowOrgEx(dc, out windowOrigin) ||
                origin.X != windowOrigin.X || origin.Y != windowOrigin.Y || GetClipBox(dc, out clip) != 2)
                return DrawNative(dc, text, count, rect, format, smooth, font);

            Rect target = (Rect)Marshal.PtrToStructure(rect, typeof(Rect));
            clip = Intersect(clip, new Rect { Right = Width, Bottom = Height });
            Rect area = (format & NoClip) != 0 ? clip : Intersect(clip, target);
            int width = area.Right - area.Left, height = area.Bottom - area.Top;
            if (width <= 0 || height <= 0) return DrawTextA(dc, text, count, rect, format);

            GdiFlush();
            ReadPixels(dib, area, beforeText);
            int result = DrawNative(dc, text, count, rect, format, smooth, font);
            if (result == 0) return result;
            GdiFlush();
            ReadPixels(dib, area, afterText);

            int left = width, top = height, right = 0, bottom = 0;
            for (int y = 0; y < height; ++y)
                for (int x = 0; x < width; ++x)
                {
                    int i = y * width + x;
                    if (beforeText[i] == afterText[i]) continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = y + 1;
                }
            if (left == width) return result;

            if (count == -1)
            {
                count = 0;
                while (count < 16384 && Marshal.ReadByte(text, count) != 0) ++count;
                if (count == 16384) return result;
            }
            var run = new Run
            {
                Rect = target, Clip = clip, Format = format, Font = font, Color = GetTextColor(dc),
                Background = GetBkColor(dc), BackgroundMode = GetBkMode(dc), Text = new byte[count],
                Bounds = new Rect { Left = area.Left + left, Top = area.Top + top,
                    Right = area.Left + right, Bottom = area.Top + bottom },
                Before = new short[(right - left) * (bottom - top)], After = new short[(right - left) * (bottom - top)]
            };
            Marshal.Copy(text, run.Text, 0, count);
            for (int y = top; y < bottom; ++y)
            {
                Array.Copy(beforeText, y * width + left, run.Before, (y - top) * (right - left), right - left);
                Array.Copy(afterText, y * width + left, run.After, (y - top) * (right - left), right - left);
            }
            Remember(run);
            return result;
        }

        static int DrawNative(IntPtr dc, IntPtr text, int count, IntPtr rect, uint format, bool smooth, LogFont font)
        {
            // Independent native dialog windows still present their own DIBs at
            // one-to-one size. Smooth those glyphs in their native draw, too.
            IntPtr replacement = smooth ? ScaledFont(font, 1, 1) : IntPtr.Zero;
            IntPtr previous = replacement == IntPtr.Zero ? IntPtr.Zero : SelectObject(dc, replacement);
            try { return DrawTextA(dc, text, count, rect, format); }
            finally { if (previous != IntPtr.Zero) SelectObject(dc, previous); }
        }

        static void ReadPixels(DibSection dib, Rect area, short[] pixels)
        {
            int width = area.Right - area.Left;
            for (int y = area.Top; y < area.Bottom; ++y)
            {
                int row = dib.Header.Height < 0 ? y : Height - 1 - y;
                Marshal.Copy(IntPtr.Add(dib.Pixels, row * dib.Stride + area.Left * 2), pixels, (y - area.Top) * width, width);
            }
        }

        static void Remember(Run run)
        {
            // A repaint can repeat hundreds of runs over a fresh background.
            // Keep one copy of each identical draw, in actual paint order.
            for (var node = captured.Last; node != null; node = node.Previous)
            {
                Run existing = node.Value;
                if (!SameRect(existing.Bounds, run.Bounds) || !SameRect(existing.Rect, run.Rect) ||
                    existing.Format != run.Format || existing.Color != run.Color ||
                    !Equal(existing.Before, run.Before) || !Equal(existing.After, run.After)) continue;
                retainedPixels -= existing.After.Length;
                captured.Remove(node);
                break;
            }
            captured.AddLast(run);
            retainedPixels += run.After.Length;
            while (captured.Count > MaximumRuns || retainedPixels > MaximumPixels)
            {
                retainedPixels -= captured.First.Value.After.Length;
                captured.RemoveFirst();
            }
            Invalidate();
        }

        static bool Equal(short[] first, short[] second)
        {
            if (first.Length != second.Length) return false;
            for (int i = 0; i < first.Length; ++i)
                if (first[i] != second[i]) return false;
            return true;
        }

        internal static IntPtr Prepare(IntPtr source)
        {
            if (dirty)
            {
                visible.Clear();
                if (captured.Count != 0 && CreateBacking(source) && BitBlt(cleanDc, 0, 0, Width, Height, source, 0, 0, Copy))
                {
                    GdiFlush();
                    Marshal.Copy(cleanPixels, frame, 0, frame.Length);
                    // Peel off complete, still-visible draws in reverse order.
                    // Matching the published pixels preserves later paint and lets
                    // native shadows and foreground glyphs be replayed in order.
                    for (var node = captured.Last; node != null; node = node.Previous)
                    {
                        Run run = node.Value;
                        if (!Matches(run)) continue;
                        Replace(run);
                        visible.Add(run);
                    }
                    if (visible.Count != 0) Marshal.Copy(frame, 0, cleanPixels, frame.Length);
                }
                dirty = false;
            }
            return visible.Count == 0 ? source : cleanDc;
        }

        static bool CreateBacking(IntPtr source)
        {
            if (cleanDc != IntPtr.Zero) return true;
            IntPtr dc = CreateCompatibleDC(source);
            if (dc == IntPtr.Zero) return false;
            var header = new DibHeader { Size = 40, Width = Width, Height = -Height, Planes = 1, Depth = 32 };
            IntPtr bitmap = CreateDIBSection(source, ref header, 0, out cleanPixels, IntPtr.Zero, 0);
            IntPtr previous = bitmap == IntPtr.Zero ? IntPtr.Zero : SelectObject(dc, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1))
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                DeleteDC(dc);
                return false;
            }
            cleanDc = dc;
            cleanBitmap = bitmap;
            cleanPrevious = previous;
            return true;
        }

        static bool Matches(Run run)
        {
            Rect rect = run.Bounds;
            int i = 0;
            for (int y = rect.Top; y < rect.Bottom; ++y)
                for (int x = rect.Left; x < rect.Right; ++x, ++i)
                    if ((frame[y * Width + x] & PixelMask) != Expand(run.After[i])) return false;
            return true;
        }

        static void Replace(Run run)
        {
            Rect rect = run.Bounds;
            int i = 0;
            for (int y = rect.Top; y < rect.Bottom; ++y)
                for (int x = rect.Left; x < rect.Right; ++x, ++i)
                {
                    if (run.Before[i] == run.After[i]) continue;
                    int rgb = Expand(run.Before[i]);
                    frame[y * Width + x] = rgb | ((rgb >> 5) & 0x070707);
                }
        }

        static int Expand(short rgb)
        { return ((rgb & 0x7c00) << 9) | ((rgb & 0x03e0) << 6) | ((rgb & 0x001f) << 3); }

        internal static bool Draw(IntPtr dc, PixelRect destination, int x, int y, int width, int height)
        {
            var source = new Rect { Left = x, Top = y, Right = x + width, Bottom = y + height };
            double scaleX = destination.Width / (double)width, scaleY = destination.Height / (double)height;
            for (int i = visible.Count - 1; i >= 0; --i)
            {
                Run run = visible[i];
                Rect overlap = Intersect(source, run.Bounds);
                if (overlap.Left >= overlap.Right || overlap.Top >= overlap.Bottom) continue;
                IntPtr font = ScaledFont(run.Font, scaleX, scaleY);
                if (font == IntPtr.Zero) return false;
                int saved = SaveDC(dc);
                if (saved == 0) return false;
                try
                {
                    Rect clip = Project(Intersect(source, run.Clip), destination, x, y, scaleX, scaleY);
                    int clipped = IntersectClipRect(dc, clip.Left, clip.Top, clip.Right, clip.Bottom);
                    if (clipped == 0) return false;
                    if (clipped == 1) continue;
                    if (SelectObject(dc, font) == IntPtr.Zero) return false;
                    SetTextColor(dc, run.Color);
                    SetBkColor(dc, run.Background);
                    SetBkMode(dc, run.BackgroundMode);
                    Rect text = Project(run.Rect, destination, x, y, scaleX, scaleY);
                    if (ReplayText(dc, run.Text, run.Text.Length, ref text, run.Format) == 0) return false;
                }
                finally { RestoreDC(dc, saved); }
            }
            return true;
        }

        static Rect Intersect(Rect first, Rect second)
        {
            return new Rect { Left = Math.Max(first.Left, second.Left), Right = Math.Min(first.Right, second.Right),
                Top = Math.Max(first.Top, second.Top), Bottom = Math.Min(first.Bottom, second.Bottom) };
        }

        static bool SameRect(Rect first, Rect second)
        { return first.Left == second.Left && first.Top == second.Top && first.Right == second.Right && first.Bottom == second.Bottom; }

        static Rect Project(Rect rect, PixelRect destination, int x, int y, double scaleX, double scaleY)
        {
            return new Rect
            {
                Left = destination.Left + (int)Math.Round((rect.Left - x) * scaleX),
                Top = destination.Top + (int)Math.Round((rect.Top - y) * scaleY),
                Right = destination.Left + (int)Math.Round((rect.Right - x) * scaleX),
                Bottom = destination.Top + (int)Math.Round((rect.Bottom - y) * scaleY)
            };
        }

        static IntPtr ScaledFont(LogFont definition, double scaleX, double scaleY)
        {
            definition = ScaleFont(definition, scaleX, scaleY);
            IntPtr font;
            if (fonts.TryGetValue(definition, out font)) return font;
            if (fonts.Count >= 128) ClearFonts();
            font = CreateFontIndirectA(ref definition);
            if (font != IntPtr.Zero) fonts.Add(definition, font);
            return font;
        }

        static LogFont ScaleFont(LogFont definition, double scaleX, double scaleY)
        {
            definition.Height = (int)Math.Round(definition.Height * scaleY);
            definition.Width = (int)Math.Round(definition.Width * scaleX);
            definition.Quality = 4; // ANTIALIASED_QUALITY, independent of monitor subpixel order
            return definition;
        }

        static void ClearFonts()
        {
            foreach (IntPtr cached in fonts.Values) DeleteObject(cached);
            fonts.Clear();
        }
    }
}
