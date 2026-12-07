using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Globalization;
using Imp2Net.Graphics;

namespace Imp2Net
{
    // Presentation and Win32 window management only. NativeMapRenderer owns map
    // geometry, cache lifetime, native dispatch and the semantic drawing scopes.
    public static class WindowedMapBridge
    {
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct WindowPosition { public IntPtr Window, InsertAfter; public int X, Y, Width, Height; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] struct MinMaxInfo { public Point Reserved, MaximumSize, MaximumPosition, MinimumTrack, MaximumTrack; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor,Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] struct GuiThreadInfo
        {
            public int Size;
            public uint Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public Rect CaretBounds;
        }

        const uint Srccopy = 0x00CC0020, WindowStyle = 0x00CF0000, Visible = 0x10000000, Child = 0x40000000;
        const uint ClipChildren = 0x02000000, ClipSiblings = 0x04000000;
        const int GwlStyle = -16, GwlWndProc = -4;
        const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10, FrameChanged = 0x20;
        static IntPtr gameWindow, viewWindow, gameProcedure, viewProcedure;
        static IntPtr uiDc, uiBitmap, uiOldBitmap, mapDc, mapBitmap, mapOldBitmap;
        static IntPtr scrollDc, scrollBitmap, scrollOldBitmap;
        static long scrollStarted;
        static Point scrollDelta;
        static bool mapFrameUsesScrollCoverage;
        const int MapScrollTimer = 0x7142;
        static IntPtr skinDc,skinBitmap,skinOldBitmap;
        static IntPtr backgroundDc,backgroundBitmap,backgroundOldBitmap;
        static IntPtr mapFrameArtDc, mapFrameArtBitmap, mapFrameArtOldBitmap;
        static bool mapFrameArtLoadAttempted;
        const int MapFrameStripWidth = 58, MapFrameArtHeight = 512;
        const int MapFrameArtWidth = 2 * MapFrameStripWidth, DibHeaderSize = 40;
        const int MapFramePixelOffset = DibHeaderSize + 256 * 4;
        const uint MapFrameTransparency = 0xff00ff;
        static IntPtr nativeCopyDc;
        public static bool NativeBitmapCopy=true;
        static long bitmapCopies,bitmapFallbacks;
        static IntPtr frameDc,frameBitmap,frameOldBitmap;
        static bool initialized, resizing, presenting, mapNeedsRedraw, presentQueued, changingMapZoom;
        const uint PresentMessage=0x8033;
        const uint MouseWheelMessage = 0x020a;
        const int WheelDelta = 120, MouseButtonMask = 0x0073;
        static int wheelRemainder;
        static int uiMouseButtons, uiMouseDispatchDepth;
        [ThreadStatic] static int mapDepth;
        static int requestedWidth = 1280, requestedHeight = 900;
        static double requestedUiScale = 1, sidebarFraction = .20, dpiScale = 1;
        static double requestedMapTextScale;
        static bool borderless;
        static uint GameStyle { get { return borderless ? 0x80000000 : WindowStyle; } }
        static long geometryGeneration;
        static long mapReadyGeneration=-1;
        static readonly Queue<double> presentTimes=new Queue<double>();
        public static HdLayout Layout { get; private set; }
        internal static int MapZoomLevel { get; private set; }
        static readonly List<Delegate> pinned = new List<Delegate>();
        static readonly List<KeyValuePair<IntPtr, IntPtr>> installed = new List<KeyValuePair<IntPtr, IntPtr>>();
        static readonly Dictionary<IntPtr, Rect> menuEdits = new Dictionary<IntPtr, Rect>();
        static readonly Stack<IntPtr> openPrompts = new Stack<IntPtr>();
        public static int ClientWidth { get; private set; }
        public static int ClientHeight { get; private set; }
        internal static double MapTextScale { get { return ResolveMapTextScale(ClientWidth, requestedMapTextScale); } }
        public static IntPtr ViewWindow { get { return viewWindow; } }
        public static bool IsEnabled { get { return initialized; } }
        public static bool InsideMapDraw { get { return mapDepth > 0; } }
        public static Func<bool> MapActive;
        internal static Action RenderMapAnimations;
        internal static Action<int, int> MapZoomChanged;
        public static Action<int, int> SizeChanged;
        public static Action RenderMap;
        // The callback receives physical, unscaled coordinates. Native map input
        // must not be clamped to the legacy 800x600 root hit-test rectangle.
        public static Func<uint, IntPtr, int, int, bool> MapMouseMessage;
        public static Func<int, int, Point?> MapCursorToProxy;
        static WindowedMapBridge() { ClientWidth = 800; ClientHeight = 600; Layout = new HdLayout(800,600,1,1,.2,0); MapZoomLevel = MapZoomGeometry.Native; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr CreateDelegate(uint exStyle, IntPtr cls, IntPtr title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool PositionDelegate(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool MoveDelegate(IntPtr window, int x, int y, int w, int h, bool repaint);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr DeferDelegate(IntPtr info, IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool BlitDelegate(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint rop);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int DibDelegate(IntPtr dest, int x, int y, int w, int h, int sx, int sy, int sw, int sh, IntPtr bits, IntPtr info, uint usage, uint rop);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr ProcedureDelegate(IntPtr window, uint message, IntPtr wp, IntPtr lp);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool ConvertPointDelegate(IntPtr window, ref Point point);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool ClientRectDelegate(IntPtr window, out Rect rect);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RectDrawDelegate(IntPtr dc, IntPtr rect, IntPtr brush);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool RectangleDelegate(IntPtr dc, int left, int top, int right, int bottom);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool PolylineDelegate(IntPtr dc, IntPtr points, int count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool LineDelegate(IntPtr dc, int x, int y);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool MoveToDelegate(IntPtr dc, int x, int y, IntPtr old);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr LongDelegate(IntPtr window, int index, IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool ShowDelegate(IntPtr window, int command);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate bool PlacementDelegate(IntPtr window, IntPtr placement);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate int PromptLoop(IntPtr window, uint flags);

        static readonly ProcedureDelegate gameHook = GameProcedure, viewHook = ViewProcedure;
        static readonly PromptLoop promptLoopHook = RunCenteredPrompt;
        static PromptLoop originalPromptLoop;
        [DllImport("ole32.dll")] static extern int CoInitialize(IntPtr reserved);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetModuleHandleA(string module);
        [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protection, out uint oldProtection);
        [DllImport("user32.dll", CharSet = CharSet.Ansi)] static extern IntPtr CreateWindowExA(uint exStyle, IntPtr cls, IntPtr title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr window, int x, int y, int w, int h, bool repaint);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr info, IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetWindowLongA(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr GetWindowLongA(IntPtr window, int index);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr window, IntPtr placement);
        [DllImport("user32.dll")] static extern IntPtr CallWindowProcA(IntPtr procedure, IntPtr window, uint message, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcA(IntPtr window, uint message, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern bool AdjustWindowRectEx(ref Rect rect, uint style, bool menu, uint exStyle);
        [DllImport("user32.dll")] static extern bool SystemParametersInfoA(uint action, uint param, out Rect rect, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr WindowFromDC(IntPtr dc);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);
        [DllImport("user32.dll")] static extern bool UpdateWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool PostMessageA(IntPtr window,uint message,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint milliseconds, IntPtr callback);
        [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, UIntPtr id);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoA(IntPtr monitor,ref MonitorInfo info);
        [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, IntPtr rect, IntPtr brush);
        [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, ref Rect rect, IntPtr brush);
        [DllImport("user32.dll")] static extern int FrameRect(IntPtr dc, IntPtr rect, IntPtr brush);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
        [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(uint color);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")] static extern bool SetPixelV(IntPtr dc, int x, int y, uint color);
        [DllImport("msimg32.dll")] static extern bool TransparentBlt(IntPtr dc, int x, int y, int width, int height, IntPtr source,
            int sx, int sy, int sw, int sh, uint transparent);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern int StretchDIBits(IntPtr dest, int x, int y, int w, int h, int sx, int sy, int sw, int sh, IntPtr bits, IntPtr info, uint usage, uint rop);
        [DllImport("gdi32.dll")] static extern bool Rectangle(IntPtr dc, int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern bool Polyline(IntPtr dc, IntPtr points, int count);
        [DllImport("gdi32.dll")] static extern bool LineTo(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")] static extern bool MoveToEx(IntPtr dc, int x, int y, IntPtr previous);
        [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr dc, int saved);
        [DllImport("gdi32.dll")] static extern int SelectClipRgn(IntPtr dc, IntPtr region);
        [DllImport("gdi32.dll")] static extern int ExcludeClipRect(IntPtr dc, int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr dc, int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern IntPtr GetCurrentObject(IntPtr dc, uint type);
        [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int width, int height, uint rop);

        public static int Initialize(IntPtr reserved)
        {
            int result = CoInitialize(reserved);
            if (initialized) return result;
            if (IntPtr.Size != 4 || GetModuleHandleA(null).ToInt32() != 0x400000) return result;
            Validate();
            ReadConfiguration();
            // Called before the first game window; dimensions below are client
            // pixels. Failure can mean a manifest/compatibility layer set it.
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            try
            {
                InstallHooks();
                // TDialogBehavior::PoseModally opens its CMcWindow before this
                // call to CWnd::RunModalLoop. Menus and tooltips bypass it.
                originalPromptLoop = (PromptLoop)Marshal.GetDelegateForFunctionPointer((IntPtr)0x6abc49, typeof(PromptLoop));
                NativePatch.Write(0x49b645, NativePatch.Branch(0xe8, 0x49b645, Marshal.GetFunctionPointerForDelegate(promptLoopHook).ToInt32()));
                initialized = true;
            }
            catch
            {
                foreach (KeyValuePair<IntPtr, IntPtr> item in installed) WritePointer(item.Key, item.Value);
                installed.Clear();
                throw;
            }
            return result;
        }
        public static void Validate()
        {
            if (IntPtr.Size != 4 || GetModuleHandleA(null).ToInt32() != 0x400000)
                throw new InvalidOperationException("Expected the 32-bit Imperialism II image at 0x400000.");
            // Current retail 1.03 map entry, independent of startup-thunk changes.
            byte[] signature = { 0x64, 0xa1, 0, 0, 0, 0, 0x6a, 0xff };
            for (int i = 0; i < signature.Length; ++i)
                if (Marshal.ReadByte(new IntPtr(0x55d070), i) != signature[i])
                    throw new InvalidOperationException("Unsupported map renderer signature.");
            NativePatch.RequireCall(0x49b645, 0x6abc49);
            foreach (string name in new string[] { "CreateWindowExA", "SetWindowPos", "MoveWindow", "DeferWindowPos", "GetClientRect", "ScreenToClient", "ClientToScreen", "FillRect", "FrameRect", "SetWindowLongA", "ShowWindow", "SetWindowPlacement", "DrawTextA" }) ImportSlot("USER32.dll", name);
            foreach (string name in new string[] { "BitBlt", "StretchDIBits", "Rectangle", "Polyline", "LineTo", "MoveToEx" }) ImportSlot("GDI32.dll", name);
        }
        static void InstallHooks()
        {
                Install("USER32.dll", "CreateWindowExA", new CreateDelegate(CreateWindow));
                Install("USER32.dll", "SetWindowPos", new PositionDelegate(PositionWindow));
                Install("USER32.dll", "MoveWindow", new MoveDelegate(MoveGameWindow));
                Install("USER32.dll", "DeferWindowPos", new DeferDelegate(DeferGameWindow));
                Install("USER32.dll", "SetWindowLongA", new LongDelegate(SetGameLong));
                Install("USER32.dll", "ShowWindow", new ShowDelegate(ShowGameWindow));
                Install("USER32.dll", "SetWindowPlacement", new PlacementDelegate(PlaceGameWindow));
                Install("USER32.dll", "GetClientRect", new ClientRectDelegate(LogicalClientRect));
                Install("USER32.dll", "ScreenToClient", new ConvertPointDelegate(ToLogicalClient));
                Install("USER32.dll", "ClientToScreen", new ConvertPointDelegate(FromLogicalClient));
                Install("GDI32.dll", "BitBlt", new BlitDelegate(CaptureBitBlt));
                Install("GDI32.dll", "StretchDIBits", new DibDelegate(CaptureDib));
                Install("USER32.dll", "FillRect", new RectDrawDelegate(CaptureFill));
                Install("USER32.dll", "FrameRect", new RectDrawDelegate(CaptureFrame));
                Install("GDI32.dll", "Rectangle", new RectangleDelegate(CaptureRectangle));
                Install("GDI32.dll", "Polyline", new PolylineDelegate(CapturePolyline));
                Install("GDI32.dll", "LineTo", new LineDelegate(CaptureLine));
                Install("GDI32.dll", "MoveToEx", new MoveToDelegate(CaptureMove));
                Install("USER32.dll", "DrawTextA", new UiTextRenderer.DrawTextHook(UiTextRenderer.Capture));
        }

        static void ReadConfiguration()
        {
            requestedMapTextScale = 0;
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dplayx.ini");
            if (!File.Exists(path)) return;
            bool graphics = false;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("[")) { graphics = line.Equals("[Graphics]", StringComparison.OrdinalIgnoreCase); continue; }
                if (!graphics || line.StartsWith(";")) continue;
                string[] pair = line.Split(new[] { '=' }, 2); double value;
                if (pair.Length != 2 || !Double.TryParse(pair[1].Split(';')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    || Double.IsNaN(value) || Double.IsInfinity(value)) continue;
                if (pair[0].Trim().Equals("WindowWidth", StringComparison.OrdinalIgnoreCase)) requestedWidth = (int)Math.Max(800, Math.Min(3840, value));
                if (pair[0].Trim().Equals("WindowHeight", StringComparison.OrdinalIgnoreCase)) requestedHeight = (int)Math.Max(600, Math.Min(2160, value));
                if (pair[0].Trim().Equals("UiScale", StringComparison.OrdinalIgnoreCase)) requestedUiScale = Math.Max(.5, Math.Min(4,value));
                if (pair[0].Trim().Equals("MapTextScale", StringComparison.OrdinalIgnoreCase)) requestedMapTextScale = value;
                if (pair[0].Trim().Equals("SidebarFraction", StringComparison.OrdinalIgnoreCase)) sidebarFraction = Math.Max(.12, Math.Min(.4,value));
                if (pair[0].Trim().Equals("EdgeScrollMargin", StringComparison.OrdinalIgnoreCase)) NativeMapInput.SetEdgeScrollMargin((int)Math.Max(8,Math.Min(128,value)));
                if (pair[0].Trim().Equals("Borderless", StringComparison.OrdinalIgnoreCase)) borderless = value!=0;
                if (pair[0].Trim().Equals("NativeBitmapCopy", StringComparison.OrdinalIgnoreCase)) NativeBitmapCopy=value!=0;
            }
        }

        internal static double ResolveMapTextScale(int clientWidth, double requestedScale)
        {
            if (requestedScale > 0) return Math.Max(1, Math.Min(1.5, requestedScale));
            double progress = Math.Max(0, Math.Min(1, (clientWidth - 800) / 1120.0));
            return 1 + .25 * progress;
        }

        // Find by PE import name, rather than trusting an address from another
        // linked executable. The game entry signature above gates this profile.
        static IntPtr ImportSlot(string library, string function)
        {
            IntPtr image = GetModuleHandleA(null);
            int pe = Marshal.ReadInt32(image, 0x3c);
            if (Marshal.ReadInt32(image, pe) != 0x4550 || Marshal.ReadInt16(image, pe + 4) != 0x14c)
                throw new InvalidOperationException("Unsupported executable headers.");
            int directory = Marshal.ReadInt32(image, pe + 0x80);
            for (int descriptor = directory; Marshal.ReadInt32(image, descriptor + 12) != 0; descriptor += 20)
            {
                string name = Marshal.PtrToStringAnsi(IntPtr.Add(image, Marshal.ReadInt32(image, descriptor + 12)));
                if (!name.Equals(library, StringComparison.OrdinalIgnoreCase)) continue;
                int names = Marshal.ReadInt32(image, descriptor), slots = Marshal.ReadInt32(image, descriptor + 16);
                if (names == 0) throw new InvalidOperationException("Import names unavailable.");
                for (int index = 0; ; index += 4)
                {
                    uint entry = unchecked((uint)Marshal.ReadInt32(image, names + index));
                    if (entry == 0) break;
                    if ((entry & 0x80000000) != 0) continue;
                    if (Marshal.PtrToStringAnsi(IntPtr.Add(image, checked((int)entry + 2))) == function)
                        return IntPtr.Add(image, slots + index);
                }
            }
            throw new InvalidOperationException("Required game import not found: " + library + "!" + function);
        }
        static void WritePointer(IntPtr address, IntPtr value)
        {
            uint protection, ignored;
            if (!VirtualProtect(address, (UIntPtr)4, 0x40, out protection)) throw new System.ComponentModel.Win32Exception();
            Marshal.WriteIntPtr(address, value);
            if(!VirtualProtect(address, (UIntPtr)4, protection, out ignored)) throw new System.ComponentModel.Win32Exception();
        }
        static void Install(string library, string name, Delegate callback)
        {
            IntPtr slot = ImportSlot(library, name), previous = Marshal.ReadIntPtr(slot);
            pinned.Add(callback);
            installed.Add(new KeyValuePair<IntPtr, IntPtr>(slot, previous));
            WritePointer(slot, Marshal.GetFunctionPointerForDelegate(callback));
        }
        static string ReadName(IntPtr value) { return unchecked((uint)value.ToInt32()) > 0xffff ? Marshal.PtrToStringAnsi(value) : String.Empty; }
        static bool Active { get { return MapActive != null && MapActive(); } }
        static bool IsScreen(IntPtr dc)
        {
            if (dc == IntPtr.Zero) return false;
            IntPtr window = WindowFromDC(dc);
            return window != IntPtr.Zero && (window == viewWindow || window == gameWindow);
        }

        static void ComputeCenteredFrame(uint style, bool hasMenu, uint ex, out int x, out int y, out int outerW, out int outerH)
        {
            Rect workArea;
            MonitorInfo monitor=new MonitorInfo { Size=Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr monitorHandle=gameWindow==IntPtr.Zero ? MonitorFromPoint(new Point(),2) : MonitorFromWindow(gameWindow,2);
            if(GetMonitorInfoA(monitorHandle,ref monitor)) workArea=borderless ? monitor.Monitor : monitor.Work;
            else if (!SystemParametersInfoA(48, 0, out workArea, 0) || workArea.Right <= workArea.Left || workArea.Bottom <= workArea.Top)
                workArea = new Rect { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
            if(borderless) { x=workArea.Left;y=workArea.Top;outerW=Math.Min(3840,workArea.Right-x);outerH=Math.Min(2160,workArea.Bottom-y);return; }
            Rect frame = new Rect { Right = requestedWidth, Bottom = requestedHeight };
            AdjustWindowRectEx(ref frame, style, hasMenu, ex);
            int workW = workArea.Right - workArea.Left, workH = workArea.Bottom - workArea.Top;
            outerW = Math.Min(frame.Right - frame.Left, workW);
            outerH = Math.Min(frame.Bottom - frame.Top, workH);
            x = workArea.Left + Math.Max(0, (workW - outerW) / 2);
            y = workArea.Top + Math.Max(0, (workH - outerH) / 2);
        }

        static IntPtr CreateWindow(uint ex, IntPtr cls, IntPtr title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param)
        {
            string className = ReadName(cls), caption = ReadName(title);
            bool view = className.IndexOf("AmbitGameWindow", StringComparison.OrdinalIgnoreCase) >= 0;
            bool game = parent == IntPtr.Zero && (view || caption.IndexOf("Imperialism", StringComparison.OrdinalIgnoreCase) >= 0);
            // The native TEditText creates a Win32 EDIT directly on the game
            // canvas. Windows paints it and sends input at its HWND bounds.
            bool menuEdit = (style & Child) != 0 && parent != IntPtr.Zero && (parent == viewWindow || parent == gameWindow)
                && className.Equals("EDIT", StringComparison.OrdinalIgnoreCase) && !Active;
            Rect logical = new Rect();
            if (menuEdit)
            {
                logical = new Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
                MapMenuEdit(logical, out x, out y, out w, out h);
            }
            if (game)
            {
                style = GameStyle | Visible | ClipChildren;
                ComputeCenteredFrame(style, menu != IntPtr.Zero, ex, out x, out y, out w, out h);
            }
            if (view && parent != IntPtr.Zero)
            {
                Rect client; GetClientRect(parent, out client);
                x = y = 0; w = Math.Max(800, client.Right); h = Math.Max(600, client.Bottom);
                style |= ClipChildren | ClipSiblings;
            }
            IntPtr window = CreateWindowExA(ex, cls, title, style, x, y, w, h, parent, menu, instance, param);
            if (window == IntPtr.Zero) return window;
            if (menuEdit)
            {
                menuEdits.Add(window, logical);
                UiTextRenderer.ResizeEditFont(window, Layout.Menu.Width / 800.0);
            }
            if (game) { gameWindow = window; ConfigureGame(); }
            if (view)
            {
                viewWindow = window;
                if (gameWindow == IntPtr.Zero) { gameWindow = parent; ConfigureGame(); }
                viewProcedure = SetWindowLongA(window, GwlWndProc, Marshal.GetFunctionPointerForDelegate(viewHook));
                ResizeFromWindow();
            }
            return window;
        }
        static void ConfigureGame()
        {
            if (gameWindow == IntPtr.Zero || gameProcedure != IntPtr.Zero) return;
            SetWindowLongA(gameWindow, GwlStyle, new IntPtr(unchecked((int)(GameStyle | Visible | ClipChildren))));
            gameProcedure = SetWindowLongA(gameWindow, GwlWndProc, Marshal.GetFunctionPointerForDelegate(gameHook));
            int x, y, outerW, outerH;
            ComputeCenteredFrame(GameStyle, false, 0, out x, out y, out outerW, out outerH);
            SetWindowPos(gameWindow, IntPtr.Zero, x, y, outerW, outerH, NoZOrder | FrameChanged | 0x40);
        }
        static bool PositionWindow(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags)
        {
            if (window == gameWindow) flags |= NoSize | NoMove | NoZOrder;
            if (window == viewWindow && window != gameWindow) { x = y = 0; w = ClientWidth; h = ClientHeight; flags &= ~(NoSize | NoMove); after = IntPtr.Zero; flags |= NoZOrder; }
            if ((flags & (NoMove | NoSize)) != (NoMove | NoSize) && openPrompts.Contains(window))
            {
                Point location;
                if (TryPromptLocation(window, (flags & NoSize) == 0 ? w : 0, (flags & NoSize) == 0 ? h : 0, out location))
                {
                    x = location.X; y = location.Y; flags &= ~NoMove;
                }
            }
            Rect previous;
            if ((flags & (NoMove | NoSize)) != (NoMove | NoSize) && menuEdits.TryGetValue(window, out previous))
            {
                if ((flags & NoMove) != 0) { x = previous.Left; y = previous.Top; }
                if ((flags & NoSize) != 0) { w = previous.Right - previous.Left; h = previous.Bottom - previous.Top; }
                Rect logical = new Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
                MapMenuEdit(logical, out x, out y, out w, out h);
                if (!SetWindowPos(window, after, x, y, w, h, flags)) return false;
                if (menuEdits.ContainsKey(window)) menuEdits[window] = logical;
                return true;
            }
            return SetWindowPos(window, after, x, y, w, h, flags);
        }
        static int RunCenteredPrompt(IntPtr nativeWindow, uint flags)
        {
            IntPtr window = Marshal.ReadIntPtr(nativeWindow, 0x1c); // CWnd::m_hWnd
            IntPtr parent = GetParent(window);
            if (window == viewWindow || parent == IntPtr.Zero || (parent != gameWindow && parent != viewWindow))
                return originalPromptLoop(nativeWindow, flags);
            openPrompts.Push(window);
            try
            {
                CenterPrompt(window);
                return originalPromptLoop(nativeWindow, flags);
            }
            finally { openPrompts.Pop(); RequestPresent(); }
        }
        static bool TryPromptLocation(IntPtr window, int width, int height, out Point location)
        {
            location = new Point();
            IntPtr parent = GetParent(window);
            Rect client;
            if (parent == IntPtr.Zero || !GetClientRect(gameWindow, out client)) return false;
            if (width <= 0 || height <= 0)
            {
                Rect bounds;
                if (!GetWindowRect(window, out bounds)) return false;
                width = bounds.Right - bounds.Left; height = bounds.Bottom - bounds.Top;
            }
            location.X = Math.Max(0, (client.Right - width) / 2);
            location.Y = Math.Max(0, (client.Bottom - height) / 2);
            if (!ClientToScreen(gameWindow, ref location)) return false;
            return (GetWindowLongA(window, GwlStyle).ToInt32() & Child) == 0 || ScreenToClient(parent, ref location);
        }
        static void CenterPrompt(IntPtr window)
        {
            Point location;
            if (TryPromptLocation(window, 0, 0, out location))
                SetWindowPos(window, IntPtr.Zero, location.X, location.Y, 0, 0, NoSize | NoZOrder | NoActivate);
        }
        static void MapMenuEdit(Rect logical, out int x, out int y, out int width, out int height)
        {
            Point origin = LogicalToPhysical(new Point { X = logical.Left, Y = logical.Top }, false);
            Point end = LogicalToPhysical(new Point { X = logical.Right, Y = logical.Bottom }, false);
            x = origin.X; y = origin.Y; width = end.X - origin.X; height = end.Y - origin.Y;
        }
        static void RelayoutMenuEdits()
        {
            if (menuEdits.Count == 0) return;
            foreach (IntPtr window in new List<IntPtr>(menuEdits.Keys))
            {
                Rect logical;
                if (!menuEdits.TryGetValue(window, out logical)) continue;
                int x, y, width, height;
                MapMenuEdit(logical, out x, out y, out width, out height);
                SetWindowPos(window, IntPtr.Zero, x, y, width, height, NoZOrder | NoActivate);
                if (menuEdits.ContainsKey(window)) UiTextRenderer.ResizeEditFont(window, Layout.Menu.Width / 800.0);
            }
        }
        static void TrackChildDestruction(uint message, IntPtr wp, IntPtr lp)
        {
            if (message == 0x210 && (wp.ToInt32() & 0xffff) == 2) // WM_PARENTNOTIFY / WM_DESTROY
                menuEdits.Remove(lp);
        }
        static IntPtr SetGameLong(IntPtr window, int index, IntPtr value)
        {
            if (window == gameWindow && index == GwlStyle)
                value = new IntPtr(unchecked((int)(GameStyle | Visible | ClipChildren)));
            else if (window == viewWindow && index == GwlStyle)
                value = new IntPtr(value.ToInt32() | (int)(ClipChildren | ClipSiblings));
            // Preserve the bridge subclass when the engine replaces its native
            // WndProc after CreateWindowEx has returned.
            if (index == GwlWndProc && window == gameWindow && gameProcedure != IntPtr.Zero)
            { IntPtr old = gameProcedure; gameProcedure = value; return old; }
            if (index == GwlWndProc && window == viewWindow && viewProcedure != IntPtr.Zero)
            { IntPtr old = viewProcedure; viewProcedure = value; return old; }
            return SetWindowLongA(window, index, value);
        }
        static bool ShowGameWindow(IntPtr window, int command)
        {
            // Calls imported by the engine must not force its old fullscreen
            // startup. The title-bar maximize button uses the OS window manager
            // directly, so user maximize/minimize/restore continue to work.
            if (window == gameWindow && (command == 3 || command == 10)) command = 1;
            return ShowWindow(window, command);
        }
        static bool PlaceGameWindow(IntPtr window, IntPtr placement)
        {
            // The engine's saved placement is an 800x600 fullscreen rectangle.
            // Resizing and user window state are owned by the OS in this mode.
            if (window == gameWindow) return true;
            return SetWindowPlacement(window, placement);
        }
        static bool MoveGameWindow(IntPtr window, int x, int y, int w, int h, bool repaint)
        {
            if (window == gameWindow) return true;
            if (window == viewWindow && window != gameWindow) { x = y = 0; w = ClientWidth; h = ClientHeight; }
            return MoveWindow(window, x, y, w, h, repaint);
        }
        static IntPtr DeferGameWindow(IntPtr info, IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags)
        {
            if (window == gameWindow) flags |= NoSize | NoMove | NoZOrder;
            if (window == viewWindow && window != gameWindow) { x = y = 0; w = ClientWidth; h = ClientHeight; flags &= ~(NoSize | NoMove); flags |= NoZOrder; }
            return DeferWindowPos(info, window, after, x, y, w, h, flags);
        }
        static void ResizeFromWindow(bool force=false)
        {
            if (resizing || gameWindow == IntPtr.Zero) return;
            Rect client;
            if (!GetClientRect(gameWindow, out client) || client.Right < 800 || client.Bottom < 600) return;
            int width = Math.Min(3840, client.Right), height = Math.Min(2160, client.Bottom);
            double nextDpi = 1;
            try { uint dpi = GetDpiForWindow(gameWindow); if (dpi != 0) nextDpi = Math.Max(.5,Math.Min(4,dpi / 96.0)); } catch (EntryPointNotFoundException) { }
            if (!force && width == ClientWidth && height == ClientHeight && nextDpi == dpiScale && mapDc != IntPtr.Zero) return;
            resizing = true;
            try
            {
                ReplaceMapBacking(width, height);
                ClientWidth = width; ClientHeight = height;
                dpiScale = nextDpi;
                Layout = new HdLayout(width,height,requestedUiScale,dpiScale,sidebarFraction,++geometryGeneration);
                NativeMapRenderer.Log("Layout " + Layout);
                mapNeedsRedraw = true;
                if (viewWindow != IntPtr.Zero && viewWindow != gameWindow) SetWindowPos(viewWindow, IntPtr.Zero, 0, 0, width, height, NoZOrder);
                RelayoutMenuEdits();
                foreach (IntPtr prompt in openPrompts.ToArray()) CenterPrompt(prompt);
                if (SizeChanged != null) SizeChanged(width, height);
                if (viewWindow != IntPtr.Zero) InvalidateRect(viewWindow, IntPtr.Zero, false);
            }
            finally { resizing = false; }
        }

        static void MakeBacking(IntPtr reference, int width, int height, out IntPtr dc, out IntPtr bitmap, out IntPtr previous)
        {
            dc = CreateCompatibleDC(reference); bitmap = CreateCompatibleBitmap(reference, width, height); previous = IntPtr.Zero;
            if (dc == IntPtr.Zero || bitmap == IntPtr.Zero)
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                if (dc != IntPtr.Zero) DeleteDC(dc);
                dc=bitmap=IntPtr.Zero;
                throw new InvalidOperationException("Cannot allocate window presentation backing.");
            }
            previous = SelectObject(dc, bitmap);
            if(previous==IntPtr.Zero || previous==new IntPtr(-1) || !PatBlt(dc, 0, 0, width, height, 0x42))
            {
                if(previous!=IntPtr.Zero && previous!=new IntPtr(-1)) SelectObject(dc,previous);
                DeleteObject(bitmap);DeleteDC(dc);dc=bitmap=previous=IntPtr.Zero;
                throw new InvalidOperationException("Cannot initialize window presentation backing.");
            }
        }
        static void ReleaseBacking(ref IntPtr dc, ref IntPtr bitmap, ref IntPtr previous)
        {
            if (dc != IntPtr.Zero && previous != IntPtr.Zero) SelectObject(dc, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            dc = bitmap = previous = IntPtr.Zero;
        }
        static void EnsureBacking()
        {
            if (mapDc != IntPtr.Zero && uiDc != IntPtr.Zero) return;
            ReplaceMapBacking(ClientWidth, ClientHeight);
        }
        static void ReplaceMapBacking(int width, int height)
        {
            IntPtr reference = GetDC(viewWindow != IntPtr.Zero ? viewWindow : gameWindow);
            if (reference == IntPtr.Zero) return;
            try
            {
                IntPtr dc, bitmap, previous;
                IntPtr nextFrameDc=IntPtr.Zero,nextFrameBitmap=IntPtr.Zero,nextFrameOld=IntPtr.Zero;
                MakeBacking(reference, width, height, out dc, out bitmap, out previous);
                try
                {
                    MakeBacking(reference,width,height,out nextFrameDc,out nextFrameBitmap,out nextFrameOld);
                    if (uiDc == IntPtr.Zero) MakeBacking(reference, 800, 600, out uiDc, out uiBitmap, out uiOldBitmap);
                }
                catch {
                    ReleaseBacking(ref dc,ref bitmap,ref previous);
                    ReleaseBacking(ref nextFrameDc,ref nextFrameBitmap,ref nextFrameOld);
                    throw;
                }
                ReleaseBacking(ref mapDc, ref mapBitmap, ref mapOldBitmap);
                ReleaseScrollBacking();
                ReleaseBacking(ref frameDc,ref frameBitmap,ref frameOldBitmap);
                ReleaseBacking(ref backgroundDc,ref backgroundBitmap,ref backgroundOldBitmap);
                if(nativeCopyDc!=IntPtr.Zero){DeleteDC(nativeCopyDc);nativeCopyDc=IntPtr.Zero;}
                mapDc = dc; mapBitmap = bitmap; mapOldBitmap = previous;
                frameDc=nextFrameDc;frameBitmap=nextFrameBitmap;frameOldBitmap=nextFrameOld;
            }
            finally { ReleaseDC(viewWindow != IntPtr.Zero ? viewWindow : gameWindow, reference); }
        }
        static IntPtr Target(IntPtr dc)
        {
            if (!IsScreen(dc)) return dc;
            EnsureBacking();
            return mapDepth > 0 ? mapDc : uiDc;
        }
        public static void BeginMapDraw() { ++mapDepth; }
        public static void MapFrameReady(bool scrollCoverage = false)
        {
            mapReadyGeneration = Layout.Generation;
            mapNeedsRedraw = false;
            mapFrameUsesScrollCoverage = scrollCoverage || IsMapScrolling;
        }
        static void EnsureMapFrame()
        {
            if(!resizing && !changingMapZoom && Active && RenderMap!=null && (mapNeedsRedraw || mapReadyGeneration!=Layout.Generation))
            { mapNeedsRedraw=false;RenderMap(); }
        }
        public static void EndMapDraw(bool requestPresent = true)
        {
            if (mapDepth > 0) --mapDepth;
            if (mapDepth == 0 && requestPresent) RequestPresent();
        }
        internal static void RequestPresent()
        {
            if(viewWindow==IntPtr.Zero || presentQueued) return;
            presentQueued=true;
            if(!PostMessageA(viewWindow,PresentMessage,IntPtr.Zero,IntPtr.Zero)) presentQueued=false;
        }
        public static void PresentNativeMap(IntPtr sourceDc, int sx, int sy, int width, int height, int x, int y)
        {
            EnsureBacking();
            if (mapDc != IntPtr.Zero) BitBlt(mapDc, x, y, width, height, sourceDc, sx, sy, Srccopy);
            if (mapDepth == 0) RequestPresent();
        }
        public static void PresentNativeMapDib(IntPtr bits, IntPtr bitmapInfo, int sx, int sy, int width, int height, int x, int y, bool scrollCoverage = false)
        {
            EnsureBacking();
            int bitmapHeight = Marshal.ReadInt32(bitmapInfo, 8);
            // StretchDIBits measures its source Y from the lower edge even for
            // a top-down DIB. The callers use top-left bitmap coordinates.
            int sourceY = Math.Abs(bitmapHeight) - sy - height;
            IntPtr destination = scrollCoverage ? scrollDc : mapDc;
            if (scrollCoverage) { x += MapScrollGeometry.Guard - 10; y += MapScrollGeometry.Guard - 58; }
            if (destination != IntPtr.Zero) StretchDIBits(destination, x, y, width, height, sx, sourceY, width, height, bits, bitmapInfo, 0, Srccopy);
            if (scrollCoverage) CopyScrollCenter();
            if (mapDepth == 0) RequestPresent();
        }
        public static bool PresentNativeMapBitmap(IntPtr bitmap,int sx,int sy,int width,int height,int x,int y,bool scrollCoverage = false)
        {
            EnsureBacking();
            if(!NativeBitmapCopy || bitmap==IntPtr.Zero || mapDc==IntPtr.Zero){bitmapFallbacks++;return false;}
            if(nativeCopyDc==IntPtr.Zero)nativeCopyDc=CreateCompatibleDC(mapDc);
            if(nativeCopyDc==IntPtr.Zero){bitmapFallbacks++;return false;}
            // Borrow the native bitmap only during this copy. It can be selected
            // into just one DC; the engine retains ownership and all its state.
            IntPtr previous=SelectObject(nativeCopyDc,bitmap);
            if(previous==IntPtr.Zero || previous==new IntPtr(-1)){bitmapFallbacks++;return false;}
            bool copied;
            IntPtr destination = scrollCoverage ? scrollDc : mapDc;
            if (scrollCoverage) { x += MapScrollGeometry.Guard - 10; y += MapScrollGeometry.Guard - 58; }
            try {copied=BitBlt(destination,x,y,width,height,nativeCopyDc,sx,sy,Srccopy);if(copied)copied=GdiFlush();}
            finally {SelectObject(nativeCopyDc,previous);}
            if(copied){if(scrollCoverage)CopyScrollCenter();bitmapCopies++;if(mapDepth==0)RequestPresent();}else bitmapFallbacks++;
            return copied;
        }
        static void CopyScrollCenter()
        {
            int width = MapZoomGeometry.NativeExtent(Layout.Map.Width, MapZoomLevel);
            int height = MapZoomGeometry.NativeExtent(Layout.Map.Height, MapZoomLevel);
            BitBlt(mapDc, 10, 58, width, height, scrollDc, MapScrollGeometry.Guard, MapScrollGeometry.Guard, Srccopy);
        }

        internal static bool IsMapScrolling { get { return scrollStarted != 0; } }
        internal static bool PrepareMapScroll()
        {
            if (viewWindow == IntPtr.Zero || mapDc == IntPtr.Zero || mapNeedsRedraw || resizing || changingMapZoom ||
                mapReadyGeneration != Layout.Generation || InsideMapDraw) return false;
            if (scrollDc == IntPtr.Zero)
                MakeBacking(mapDc, Layout.Map.Width + 2 * MapScrollGeometry.Guard, Layout.Map.Height + 2 * MapScrollGeometry.Guard,
                    out scrollDc, out scrollBitmap, out scrollOldBitmap);
            return true;
        }
        internal static void AnimateMapScroll(int dx, int dy)
        {
            // Until a new frame is published, a click still sees the old camera.
            NativeMapInput.SetDisplayedScrollOffset(MapScrollGeometry.DisplayOffset(dx, MapZoomLevel), MapScrollGeometry.DisplayOffset(dy, MapZoomLevel));
            if (SetTimer(viewWindow, (UIntPtr)MapScrollTimer, 16, IntPtr.Zero) != UIntPtr.Zero)
            {
                scrollDelta = new Point { X = dx, Y = dy };
                scrollStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            RequestPresent();
        }
        internal static void CancelMapScroll()
        {
            if (scrollStarted == 0) return;
            scrollStarted = 0;
            KillTimer(viewWindow, (UIntPtr)MapScrollTimer);
        }
        static void ReleaseScrollBacking()
        {
            CancelMapScroll();
            NativeMapInput.SetDisplayedScrollOffset(0, 0);
            ReleaseBacking(ref scrollDc, ref scrollBitmap, ref scrollOldBitmap);
        }
        static Point ScrollRemaining()
        {
            if (!IsMapScrolling) return new Point();
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - scrollStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return new Point { X = MapScrollGeometry.RemainingPixels(scrollDelta.X, ms), Y = MapScrollGeometry.RemainingPixels(scrollDelta.Y, ms) };
        }
        static byte[] ReadGamePicture(string gameDirectory, string resource, int pictureId, int width, int height, int depth)
        {
            string path = Path.Combine(gameDirectory ?? AppDomain.CurrentDomain.BaseDirectory, "Data", resource);
            try { return ReadPicture(path, pictureId, width, height, depth); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        static byte[] ReadPicture(string path, int pictureId, int width, int height, int depth)
        {
            const int resourceMagic = 0x63727372, pictureType = 0x50494354;
            const int headerSize = 16, entrySize = 16;
            int paletteEntries = depth == 8 ? 256 : 0;
            int pitch = ((width * depth + 31) / 32) * 4;
            int pictureSize = DibHeaderSize + paletteEntries * 4 + pitch * height;
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                // Version 3 stores the resource type, ID, offset and length in each directory entry.
                if (stream.Length < headerSize || reader.ReadInt32() != resourceMagic || reader.ReadInt32() != 3) return null;
                int directory = reader.ReadInt32(), count = reader.ReadInt32();
                if (directory < headerSize || directory > stream.Length || count < 0 || count > (stream.Length - directory) / entrySize) return null;
                stream.Position = directory;
                for (int i = 0; i < count; i++)
                {
                    int type = reader.ReadInt32(), id = reader.ReadInt32();
                    int offset = reader.ReadInt32(), length = reader.ReadInt32();
                    if (type != pictureType || id != pictureId) continue;
                    if (offset < directory + (long)count * entrySize || length != pictureSize || offset > stream.Length - length) return null;
                    stream.Position = offset;
                    byte[] picture = reader.ReadBytes(length);
                    if (picture.Length != length || BitConverter.ToInt32(picture, 0) != DibHeaderSize ||
                        BitConverter.ToInt32(picture, 4) != width || BitConverter.ToInt32(picture, 8) != height ||
                        BitConverter.ToInt16(picture, 12) != 1 || BitConverter.ToInt16(picture, 14) != depth || BitConverter.ToInt32(picture, 16) != 0 ||
                        (BitConverter.ToInt32(picture, 32) != 0 && BitConverter.ToInt32(picture, 32) != paletteEntries)) return null;
                    return picture;
                }
            }
            return null;
        }
        static bool DrawPictureRegion(IntPtr dc, byte[] picture, int pixelOffset, int pictureHeight, PixelRect region)
        {
            var pinned = GCHandle.Alloc(picture, GCHandleType.Pinned);
            try
            {
                IntPtr info = pinned.AddrOfPinnedObject();
                return StretchDIBits(dc, region.Left, region.Top, region.Width, region.Height,
                    region.Left, pictureHeight - region.Bottom, region.Width, region.Height,
                    IntPtr.Add(info, pixelOffset), info, 0, Srccopy) > 0;
            }
            finally { pinned.Free(); }
        }

        internal static bool EnsureMapFrameArt(string gameDirectory = null)
        {
            if (mapFrameArtLoadAttempted) return mapFrameArtDc != IntPtr.Zero;
            EnsureBacking();
            if (mapDc == IntPtr.Zero) return false;
            mapFrameArtLoadAttempted = true;

            // Load the source palette before the engine converts the artwork to its own surface format.
            byte[] picture = ReadGamePicture(gameDirectory, "GWorld.rsrc", 808, MapFrameArtWidth, MapFrameArtHeight, 8);
            if (picture == null || (BitConverter.ToUInt32(picture, DibHeaderSize + 253 * 4) & 0xffffff) != MapFrameTransparency)
            {
                NativeMapRenderer.Log("Using native map frame fallback: could not load picture 808 from Data/GWorld.rsrc.");
                return false;
            }

            MakeBacking(mapDc, MapFrameArtWidth, MapFrameArtHeight, out mapFrameArtDc, out mapFrameArtBitmap, out mapFrameArtOldBitmap);
            if (!DrawPictureRegion(mapFrameArtDc, picture, MapFramePixelOffset, MapFrameArtHeight, new PixelRect(0, 0, MapFrameArtWidth, MapFrameArtHeight)))
            {
                ReleaseBacking(ref mapFrameArtDc, ref mapFrameArtBitmap, ref mapFrameArtOldBitmap);
                NativeMapRenderer.Log("Using native map frame fallback: could not render picture 808.");
                return false;
            }

            RemoveMapFrameMatte(mapFrameArtDc);
            ReleaseBacking(ref backgroundDc, ref backgroundBitmap, ref backgroundOldBitmap);
            NativeMapRenderer.Log("Loaded scaled map frame from Data/GWorld.rsrc picture 808.");
            return true;
        }
        static void ReleaseMapFrameArt()
        {
            ReleaseBacking(ref mapFrameArtDc, ref mapFrameArtBitmap, ref mapFrameArtOldBitmap);
            mapFrameArtLoadAttempted = false;
        }
        static void RemoveMapFrameMatte(IntPtr dc)
        {
            // The original strip has a purple fringe next to its mask. Remove
            // those edge pixels before magnifying them.
            var matte = new List<Point>();
            for (int y = 0; y < MapFrameArtHeight; y++)
                for (int x = 0; x < MapFrameArtWidth; x++)
                {
                    if (GetPixel(dc, x, y) != 0x800080) continue;
                    bool bordersMask = false;
                    for (int dy = -1; dy <= 1 && !bordersMask; dy++)
                        for (int dx = -1; dx <= 1 && !bordersMask; dx++)
                            bordersMask = GetPixel(dc, x + dx, y + dy) == MapFrameTransparency;
                    if (bordersMask) matte.Add(new Point { X = x, Y = y });
                }
            foreach (Point pixel in matte) SetPixelV(dc, pixel.X, pixel.Y, MapFrameTransparency);
        }
        internal static bool UsesLegacyMapFrame(HdLayout layout)
        { return layout.Width == 800 && layout.Height == 600 && MapZoomLevel == MapZoomGeometry.Native; }
        static bool HasScaledMapFrame(HdLayout layout)
        { return mapFrameArtDc != IntPtr.Zero && (!UsesLegacyMapFrame(layout) || mapFrameUsesScrollCoverage); }
        static void DrawMapFrameArt(IntPtr dc, HdLayout layout)
        {
            PixelRect map = layout.Map;
            int leftWidth = layout.Edge(10 + MapFrameStripWidth) - map.Left;
            int rightWidth = layout.Edge(MapFrameStripWidth), right = map.Right - rightWidth;
            int topEnd = layout.Edge(122), baseTop = layout.SidebarFooter.Top;
            const int baseSource = HdLayout.SidebarBaseTop - 58;

            DrawFramePiece(dc, map.Left, map.Top, leftWidth, topEnd - map.Top, 0, 0, MapFrameStripWidth, 64);
            DrawFramePiece(dc, map.Left, topEnd, layout.Edge(11) - map.Left, baseTop - topEnd, 0, 64, 1, baseSource - 64);
            DrawFramePiece(dc, map.Left, baseTop, leftWidth, map.Bottom - baseTop, 0, baseSource, MapFrameStripWidth, MapFrameArtHeight - baseSource);
            // The right strip includes the original minimap and panel shelves.
            // Keep each at its matching sidebar row, including after resize.
            DrawFramePiece(dc, right, map.Top, rightWidth, layout.SidebarMain.Bottom - map.Top, MapFrameStripWidth, 0, MapFrameStripWidth, baseSource);
            DrawFramePiece(dc, right, baseTop, rightWidth, map.Bottom - baseTop, MapFrameStripWidth, baseSource, MapFrameStripWidth, MapFrameArtHeight - baseSource);
        }
        static void DrawFramePiece(IntPtr dc, int x, int y, int width, int height, int sx, int sy, int sw, int sh)
        {
            if (!TransparentBlt(dc, x, y, width, height, mapFrameArtDc, sx, sy, sw, sh, MapFrameTransparency))
                throw new System.ComponentModel.Win32Exception();
        }
        static void Pane(IntPtr dc, PixelRect dest, int sx, int sy, int sw, int sh)
        {
            IntPtr source = dest.Width > sw && dest.Height > sh ? UiTextRenderer.Prepare(uiDc) : uiDc;
            StretchBlt(dc, dest.Left, dest.Top, dest.Width, dest.Height, source, sx, sy, sw, sh, Srccopy);
            if (source != uiDc && !UiTextRenderer.Draw(dc, dest, sx, sy, sw, sh))
                StretchBlt(dc, dest.Left, dest.Top, dest.Width, dest.Height, uiDc, sx, sy, sw, sh, Srccopy);
        }
        const int RailLeftCapEnd = 32, RailRightCapStart = 558, SidebarShaftTop = 328;
        const int StatusRailTop = 31, StatusRailBottom = 51, StatusTileWidth = 56;
        const int SidebarLeftShaftEnd = 608, SidebarRightShaftStart = 770;
        const int SidebarTextureLeft = 609, SidebarTextureWidth = 56, SidebarTextureHeight = 46;
        const uint ClothFallbackColor = 0x221600; // COLORREF for the dark blue cloth.
        internal static void CaptureMapSkin(IntPtr dc, string gameDirectory = null)
        {
            MakeBacking(dc, 800, 600, out skinDc, out skinBitmap, out skinOldBitmap);
            // The original backdrop has the full frame before the game paints labels and controls.
            byte[] picture = ReadGamePicture(gameDirectory, "MapView.rsrc", 1031, 800, 600, 16);
            if (picture != null && DrawPictureRegion(skinDc, picture, DibHeaderSize, 600, new PixelRect(0, 0, 800, 600))) return;

            // Preserve the trim if the resource is unavailable and clear the cloth samples before tiling them.
            BitBlt(skinDc, 0, 0, 800, 600, uiDc, 0, 0, Srccopy);
            IntPtr brush = CreateSolidBrush(ClothFallbackColor);
            try
            {
                FillSkinCloth(new Rect { Left = RailLeftCapEnd, Top = StatusRailTop, Right = RailLeftCapEnd + StatusTileWidth, Bottom = StatusRailBottom }, brush);
                FillSkinCloth(new Rect { Left = SidebarTextureLeft, Top = SidebarShaftTop,
                    Right = SidebarTextureLeft + SidebarTextureWidth, Bottom = SidebarShaftTop + SidebarTextureHeight }, brush);
            }
            finally { if (brush != IntPtr.Zero) DeleteObject(brush); }
        }
        static void FillSkinCloth(Rect bounds, IntPtr brush)
        {
            if (brush == IntPtr.Zero || FillRect(skinDc, ref bounds, brush) == 0)
                PatBlt(skinDc, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x42);
        }
        static void ReleaseMapSkin()
        {
            ReleaseBacking(ref skinDc, ref skinBitmap, ref skinOldBitmap);
            ReleaseBacking(ref backgroundDc, ref backgroundBitmap, ref backgroundOldBitmap);
        }
        static void ClippedPane(IntPtr dc, PixelRect pane, int sx, int sy, int sw, int sh, PixelRect clip)
        {
            int saved = SaveDC(dc);
            try
            {
                IntersectClipRect(dc, clip.Left, clip.Top, clip.Right, clip.Bottom);
                Pane(dc, pane, sx, sy, sw, sh);
            }
            finally { RestoreDC(dc, saved); }
        }
        static void Skin(IntPtr dc, PixelRect bounds, int x, int y, int width, int height)
        {
            if (bounds.Width > 0 && bounds.Height > 0)
                StretchBlt(dc, bounds.Left, bounds.Top, bounds.Width, bounds.Height, skinDc, x, y, width, height, Srccopy);
        }
        static void TileSkin(IntPtr dc, PixelRect area, int sx, int sy, int sw, int sh, int width, int height, int anchorX, int anchorY)
        {
            if (area.Width == 0 || area.Height == 0) return;
            int firstX = area.Left - ((area.Left - anchorX) % width + width) % width;
            int firstY = area.Top - ((area.Top - anchorY) % height + height) % height;
            int saved = SaveDC(dc);
            try
            {
                // Crop partial repeats at the edges so their texture pitch
                // stays the same across the whole strip.
                IntersectClipRect(dc, area.Left, area.Top, area.Right, area.Bottom);
                for (int y = firstY; y < area.Bottom; y += height)
                    for (int x = firstX; x < area.Right; x += width)
                        StretchBlt(dc, x, y, width, height, skinDc, sx, sy, sw, sh, Srccopy);
            }
            finally { RestoreDC(dc, saved); }
        }
        static bool HasRailExtensions(HdLayout layout)
        { return layout.Top.Left > 0 && layout.Top.Right < layout.Map.Right; }
        static void DrawLiveRails(IntPtr dc, HdLayout layout)
        {
            PixelRect top = layout.Top, bottom = layout.Bottom;
            if (!HasRailExtensions(layout))
            {
                Pane(dc, top, 0, 0, 586, 58);
                Pane(dc, bottom, 0, 570, 586, 30);
                return;
            }
            // Keep status text and the ribbon in their native control panes.
            // Edge ornaments and the full-width top molding are in the skin.
            ClippedPane(dc, top, 0, 0, 586, 58, new PixelRect(top.Left + layout.Edge(RailLeftCapEnd), layout.Edge(StatusRailTop),
                top.Left + layout.Edge(RailRightCapStart), layout.Edge(StatusRailBottom)));
            ClippedPane(dc, bottom, 0, 570, 586, 30, new PixelRect(bottom.Left + layout.Edge(112), bottom.Top,
                bottom.Left + layout.Edge(480), bottom.Bottom));
        }
        static void DrawRailBand(IntPtr dc, HdLayout layout, int top, int bottom, int sx, int sy, int sw, int sh)
        {
            TileSkin(dc, new PixelRect(0, top, layout.Map.Right, bottom), sx, sy, sw, sh,
                layout.Edge(sw), bottom - top, layout.Top.Left + layout.Edge(sx), top);
        }
        static void DrawRailCaps(IntPtr dc, HdLayout layout, int top, int bottom, int sy, int sh)
        {
            int left = layout.Edge(RailLeftCapEnd), right = layout.Map.Right;
            int rightWidth = layout.Edge(586) - layout.Edge(RailRightCapStart);
            Skin(dc, new PixelRect(0, top, left, bottom), 0, sy, RailLeftCapEnd, sh);
            Skin(dc, new PixelRect(right - rightWidth, top, right, bottom), RailRightCapStart, sy, 586 - RailRightCapStart, sh);
        }
        static bool CaptureBitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint rop)
        {
            bool screen = IsScreen(dest);
            bool result = BitBlt(Target(dest), x, y, w, h, Target(source), sx, sy, rop);
            if (screen && mapDepth == 0) UiChanged();
            return result;
        }
        static int CaptureDib(IntPtr dest, int x, int y, int w, int h, int sx, int sy, int sw, int sh, IntPtr bits, IntPtr info, uint usage, uint rop)
        {
            bool screen = IsScreen(dest);
            int result = StretchDIBits(Target(dest), x, y, w, h, sx, sy, sw, sh, bits, info, usage, rop);
            if (screen && mapDepth == 0) UiChanged();
            return result;
        }
        // Primitive screen draws are uncommon in the QuickDraw engine. Copy the
        // selected pen/brush/font when retargeting so memory DC defaults do not
        // change the native raster result.
        static int PreparePrimitive(IntPtr original, out IntPtr target)
        {
            target = Target(original);
            if (target == original) return 0;
            int saved = SaveDC(target);
            foreach (uint type in new uint[] { 1, 2, 6 }) { IntPtr value = GetCurrentObject(original, type); if (value != IntPtr.Zero) SelectObject(target, value); }
            return saved;
        }
        static void FinishPrimitive(IntPtr original, IntPtr target, int saved)
        {
            if (saved != 0) RestoreDC(target, saved);
            if (target != original && mapDepth == 0) UiChanged();
        }
        static void UiChanged() { UiTextRenderer.Invalidate(); RequestPresent(); }
        static int CaptureFill(IntPtr dc, IntPtr rect, IntPtr brush) { int r = FillRect(Target(dc), rect, brush); if (IsScreen(dc) && mapDepth == 0) UiChanged(); return r; }
        static int CaptureFrame(IntPtr dc, IntPtr rect, IntPtr brush) { int r = FrameRect(Target(dc), rect, brush); if (IsScreen(dc) && mapDepth == 0) UiChanged(); return r; }
        static bool CaptureRectangle(IntPtr dc, int l, int t, int r, int b) { IntPtr target; int saved = PreparePrimitive(dc, out target); bool result = Rectangle(target, l, t, r, b); FinishPrimitive(dc, target, saved); return result; }
        static bool CapturePolyline(IntPtr dc, IntPtr points, int count) { IntPtr target; int saved = PreparePrimitive(dc, out target); bool result = Polyline(target, points, count); FinishPrimitive(dc, target, saved); return result; }
        static bool CaptureLine(IntPtr dc, int x, int y) { IntPtr target; int saved = PreparePrimitive(dc, out target); bool result = LineTo(target, x, y); FinishPrimitive(dc, target, saved); if (target != dc) MoveToEx(target, x, y, IntPtr.Zero); return result; }
        static bool CaptureMove(IntPtr dc, int x, int y, IntPtr old) { return MoveToEx(Target(dc), x, y, old); }

        public static void Present()
        {
            if (presenting || changingMapZoom || NativeMapRenderer.InsideNativeCameraMove || mapDepth>0 || viewWindow == IntPtr.Zero || uiDc == IntPtr.Zero || mapDc == IntPtr.Zero) return;
            presenting = true;
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            IntPtr dc = GetDC(viewWindow);
            try
            {
                if (dc == IntPtr.Zero) return;
                EnsureMapFrame();
                if(Active && mapReadyGeneration!=Layout.Generation) return;
                if (Active && RenderMapAnimations != null) RenderMapAnimations();
                if (!Active)
                {
                    ReleaseMapSkin();
                    // The native overview can move the camera while the HD detail pane is parked.
                    mapNeedsRedraw = true;
                }
                PresentFrame(dc,Active);
            }
            finally { if (dc != IntPtr.Zero) ReleaseDC(viewWindow, dc); presenting = false;
                presentTimes.Enqueue((System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency);
                if(presentTimes.Count>600)presentTimes.Dequeue(); }
        }
        // All background and control draws stay in memory. Publishing exactly
        // one completed image prevents visible erase/repaint phases, including
        // the many texture tiles used to extend the sidebar and menu margins.
        internal static void PresentFrame(IntPtr destination,bool active)
        {
            if(frameDc==IntPtr.Zero) return;
            Point scroll = active ? ScrollRemaining() : new Point();
            ComposeFrameAt(frameDc, active, scroll);
            int saved = openPrompts.Count != 0 || (!active && menuEdits.Count != 0) ? SaveDC(destination) : 0;
            try
            {
                if (saved != 0)
                {
                    foreach (IntPtr prompt in openPrompts) ExcludeOverlay(destination, prompt);
                    if (!active) foreach (IntPtr edit in menuEdits.Keys) ExcludeOverlay(destination, edit);
                }
                if(!BitBlt(destination,0,0,ClientWidth,ClientHeight,frameDc,0,0,Srccopy))
                    throw new System.ComponentModel.Win32Exception();
                NativeMapInput.SetDisplayedScrollOffset(MapScrollGeometry.DisplayOffset(scroll.X, MapZoomLevel), MapScrollGeometry.DisplayOffset(scroll.Y, MapZoomLevel));
                if (scroll.X == 0 && scroll.Y == 0) CancelMapScroll();
            }
            finally { if (saved != 0) RestoreDC(destination, saved); }
        }
        static void ExcludeOverlay(IntPtr destination, IntPtr window)
        {
            // The prompt or EDIT may be attached to the frame or the view.
            // Its actual bounds always convert into the view's physical pixels.
            if ((GetWindowLongA(window, GwlStyle).ToInt32() & Visible) == 0) return;
            Rect bounds;
            if (!GetWindowRect(window, out bounds)) return;
            Point origin = new Point { X = bounds.Left, Y = bounds.Top };
            Point end = new Point { X = bounds.Right, Y = bounds.Bottom };
            if (ScreenToClient(viewWindow, ref origin) && ScreenToClient(viewWindow, ref end))
                ExcludeClipRect(destination, origin.X, origin.Y, end.X, end.Y);
        }
        // Kept separate from GetDC/ReleaseDC so the real GDI compositor can be
        // checked against synthetic source pixels without starting the game.
        internal static void ComposeFrame(IntPtr dc,bool active)
        { ComposeFrameAt(dc, active, active ? ScrollRemaining() : new Point()); }

        static void ComposeFrameAt(IntPtr dc, bool active, Point scroll)
        {
                int saved = SaveDC(dc);
                try
                {
                    SelectClipRgn(dc, IntPtr.Zero);
                    if (active)
                    {
                        if (skinDc == IntPtr.Zero) CaptureMapSkin(dc);
                        HdLayout layout = Layout;
                        PixelRect map = layout.Map;
                        if(backgroundDc==IntPtr.Zero) {
                            MakeBacking(dc,ClientWidth,ClientHeight,out backgroundDc,out backgroundBitmap,out backgroundOldBitmap);
                            DrawStaticBackground(backgroundDc,layout);
                        }
                        SetStretchBltMode(dc,3); // COLORONCOLOR: deterministic bitmap UI scaling
                        DrawMapBacking(dc, map, scroll);
                        if (HasScaledMapFrame(layout)) DrawMapFrameArt(dc, layout);
                        BitBlt(dc,0,0,map.Right,map.Top,backgroundDc,0,0,Srccopy);
                        BitBlt(dc,0,map.Bottom,map.Right,ClientHeight-map.Bottom,backgroundDc,0,map.Bottom,Srccopy);
                        BitBlt(dc,0,map.Top,map.Left,map.Height,backgroundDc,0,map.Top,Srccopy);
                        BitBlt(dc,map.Right,0,ClientWidth-map.Right,ClientHeight,backgroundDc,map.Right,0,Srccopy);
                        DrawLiveRails(dc, layout);
                        DrawLiveSidebar(dc, layout);
                    }
                    else
                    {
                        PatBlt(dc, 0, 0, ClientWidth, ClientHeight, 0x42);
                        SetStretchBltMode(dc,3);
                        Pane(dc,Layout.Menu,0,0,800,600);
                    }
                }
                finally { RestoreDC(dc, saved); }
        }
        static void DrawMapBacking(IntPtr dc, PixelRect map, Point scroll)
        {
            int zoom = MapZoomLevel;
            bool scrolling = scroll.X != 0 || scroll.Y != 0;
            if (!scrolling && zoom == MapZoomGeometry.Native)
            {
                BitBlt(dc, map.Left, map.Top, map.Width, map.Height, mapDc, 10, 58, Srccopy);
                return;
            }

            int width = MapZoomGeometry.NativeExtent(map.Width, zoom);
            int height = MapZoomGeometry.NativeExtent(map.Height, zoom);
            // An odd pane edge can cut through the last enlarged source pixel.
            int saved = SaveDC(dc);
            try
            {
                IntersectClipRect(dc, map.Left, map.Top, map.Right, map.Bottom);
                int displayWidth = MapZoomGeometry.StretchedExtent(width, zoom), displayHeight = MapZoomGeometry.StretchedExtent(height, zoom);
                if (scrolling)
                {
                    int x = MapScrollGeometry.Guard - scroll.X, y = MapScrollGeometry.Guard - scroll.Y;
                    CopyMapLayer(dc, map.Left, map.Top, displayWidth, displayHeight, scrollDc, x, y, width, height);
                }
                int left = map.Left + MapScrollGeometry.DisplayOffset(scroll.X, zoom);
                int top = map.Top + MapScrollGeometry.DisplayOffset(scroll.Y, zoom);
                CopyMapLayer(dc, left, top, displayWidth, displayHeight, mapDc, 10, 58, width, height);
            }
            finally { RestoreDC(dc, saved); }
        }
        static void CopyMapLayer(IntPtr dc, int x, int y, int w, int h, IntPtr source, int sx, int sy, int sw, int sh)
        {
            if (w == sw && h == sh) BitBlt(dc, x, y, w, h, source, sx, sy, Srccopy);
            else StretchBlt(dc, x, y, w, h, source, sx, sy, sw, sh, Srccopy);
        }
        static void DrawStaticBackground(IntPtr dc,HdLayout layout)
        {
            PixelRect map = layout.Map;
            SetStretchBltMode(dc, 3);
            int statusTop = layout.Edge(StatusRailTop), statusBottom = layout.Edge(StatusRailBottom);
            DrawRailBand(dc, layout, 0, statusTop, 150, 0, 50, StatusRailTop);
            DrawRailBand(dc, layout, statusTop, statusBottom, RailLeftCapEnd, StatusRailTop, StatusTileWidth, StatusRailBottom - StatusRailTop);
            DrawRailBand(dc, layout, statusBottom, map.Top, RailLeftCapEnd, StatusRailBottom, 50, 58 - StatusRailBottom);
            DrawRailBand(dc, layout, map.Bottom, layout.Height, 64, 570, 50, 30);
            if (HasRailExtensions(layout))
            {
                DrawRailCaps(dc, layout, statusTop, statusBottom, StatusRailTop, StatusRailBottom - StatusRailTop);
                DrawRailCaps(dc, layout, map.Bottom, layout.Height, 570, 30);
            }

            // Match the cap heights on both sides of the map seam.
            bool scaledFrame = HasScaledMapFrame(layout);
            int topEnd = scaledFrame ? layout.Edge(122) : map.Top + 64;
            int baseTop = scaledFrame ? layout.SidebarFooter.Top : map.Bottom - 60;
            Skin(dc, new PixelRect(0, map.Top, map.Left, topEnd), 0, 58, 10, 64);
            // Sample below the unit sprite that can appear at the left of a
            // captured UI backing when a unit is selected on the first frame.
            int shaftSourceTop = map.Height == 512 ? 122 : 256;
            Skin(dc, new PixelRect(0, topEnd, map.Left, baseTop), 0, shaftSourceTop, 10, 510 - shaftSourceTop);
            Skin(dc, new PixelRect(0, baseTop, map.Left, map.Bottom), 0, 510, 10, 60);

            int shaftTop = layout.Edge(SidebarShaftTop), shaftBottom = layout.SidebarFooter.Top;
            int leftShaftEnd = map.Right + layout.Edge(SidebarLeftShaftEnd - 586);
            int rightShaftStart = map.Right + layout.Edge(SidebarRightShaftStart - 586);
            // Keep the native textile pitch through the extended sidebar.
            TileSkin(dc, new PixelRect(map.Right, shaftTop, layout.Width, layout.SidebarBottomBorder.Top),
                SidebarTextureLeft, SidebarShaftTop, SidebarTextureWidth, SidebarTextureHeight,
                layout.Edge(SidebarTextureWidth), layout.Edge(SidebarTextureHeight), map.Right + layout.Edge(SidebarTextureLeft - 586), shaftTop);
            int shaftHeight = HdLayout.SidebarBaseTop - SidebarShaftTop;
            Skin(dc, new PixelRect(map.Right, shaftTop, leftShaftEnd, shaftBottom), 586, SidebarShaftTop, SidebarLeftShaftEnd - 586, shaftHeight);
            Skin(dc, new PixelRect(rightShaftStart, shaftTop, layout.Width, shaftBottom), SidebarRightShaftStart, SidebarShaftTop, 800 - SidebarRightShaftStart, shaftHeight);
        }
        static void DrawLiveSidebar(IntPtr dc, HdLayout layout)
        {
            const int baseTop = HdLayout.SidebarBaseTop, leftBaseEnd = HdLayout.SidebarLeftBaseEnd, rightBaseStart = HdLayout.SidebarRightBaseStart;
            PixelRect main = layout.SidebarMain;
            int shaftTop = layout.Edge(SidebarShaftTop);
            // Only the lower stone shafts are stretched. Contents continue
            // using the same proportional mapping as their hit regions.
            ClippedPane(dc, main, 586, 0, 214, baseTop, new PixelRect(main.Left, 0, main.Right, shaftTop));
            ClippedPane(dc, main, 586, 0, 214, baseTop, new PixelRect(main.Left + layout.Edge(SidebarLeftShaftEnd - 586), shaftTop,
                main.Left + layout.Edge(SidebarRightShaftStart - 586), main.Bottom));
            DrawSidebarDataFoot(dc, layout);
            Pane(dc, layout.SidebarLeftFoot, 586, baseTop, leftBaseEnd - 586, 600 - baseTop);
            Pane(dc, layout.SidebarRightFoot, rightBaseStart, baseTop, 800 - rightBaseStart, 600 - baseTop);
            Pane(dc, layout.SidebarBottomBorder, leftBaseEnd, 592, rightBaseStart - leftBaseEnd, 8);
        }
        const int SidebarMoldingTop = 527, SidebarMoldingBottom = 533;
        static PixelRect SidebarMoldingBounds(PixelRect pane, int sourceHeight, int left, int right)
        {
            const int sourceLeft = HdLayout.SidebarLeftBaseEnd;
            const int sourceWidth = HdLayout.SidebarRightBaseStart - sourceLeft;
            const int sourceTop = HdLayout.SidebarBaseTop;
            return new PixelRect(
                pane.Left + ((left - sourceLeft) * pane.Width + sourceWidth / 2) / sourceWidth,
                pane.Top + ((SidebarMoldingTop - sourceTop) * pane.Height + sourceHeight / 2) / sourceHeight,
                pane.Left + ((right - sourceLeft) * pane.Width + sourceWidth / 2) / sourceWidth,
                pane.Top + ((SidebarMoldingBottom - sourceTop) * pane.Height + sourceHeight / 2) / sourceHeight);
        }
        static void DrawSidebarDataFoot(IntPtr dc, HdLayout layout)
        {
            const int left = HdLayout.SidebarLeftBaseEnd, right = HdLayout.SidebarRightBaseStart;
            const int top = HdLayout.SidebarBaseTop, dataHeight = 592 - top, footerHeight = 600 - top;
            const int leftMoldingEnd = 622, rightMoldingStart = 754;
            PixelRect data = layout.SidebarDataFoot;
            if (data.Top == layout.SidebarFooter.Top)
            {
                Pane(dc, data, left, top, right - left, dataHeight);
                return;
            }

            // Both bases overhang the lower live pane at the height of their molding.
            // Carry those narrow strips down with the bases when the layout separates them.
            PixelRect leftCut = SidebarMoldingBounds(data, dataHeight, left, leftMoldingEnd);
            PixelRect rightCut = SidebarMoldingBounds(data, dataHeight, rightMoldingStart, right);
            int saved = SaveDC(dc);
            try
            {
                ExcludeClipRect(dc, leftCut.Left, leftCut.Top, leftCut.Right, leftCut.Bottom);
                ExcludeClipRect(dc, rightCut.Left, rightCut.Top, rightCut.Right, rightCut.Bottom);
                Pane(dc, data, left, top, right - left, dataHeight);
            }
            finally { RestoreDC(dc, saved); }

            var footer = new PixelRect(data.Left, layout.SidebarFooter.Top, data.Right, layout.Height);
            ClippedPane(dc, footer, left, top, right - left, footerHeight, SidebarMoldingBounds(footer, footerHeight, left, leftMoldingEnd));
            ClippedPane(dc, footer, left, top, right - left, footerHeight, SidebarMoldingBounds(footer, footerHeight, rightMoldingStart, right));
        }
        public static Point PhysicalToLogical(Point p, bool map)
        {
            GeometryPoint result;
            Layout.TryUiToLogical(p.X,p.Y,map,out result);
            return new Point { X=(int)Math.Floor(result.X), Y=(int)Math.Floor(result.Y) };
        }
        public static Point LogicalToPhysical(Point p, bool map)
        {
            GeometryPoint result=Layout.UiToPhysical(p.X,p.Y,map);
            return new Point { X=(int)Math.Round(result.X), Y=(int)Math.Round(result.Y) };
        }
        static bool LogicalClientRect(IntPtr window, out Rect rect)
        {
            bool result = GetClientRect(window, out rect);
            if (window == viewWindow) rect = new Rect { Right = 800, Bottom = 600 };
            return result;
        }
        static bool ToLogicalClient(IntPtr window, ref Point point)
        {
            bool result = ScreenToClient(window, ref point);
            if (result && window == viewWindow)
            {
                point=CursorToLogical(point,Active);
            }
            return result;
        }
        internal static Point CursorToLogical(Point point,bool map)
        {
            // Native sliders and scroll controls poll ScreenToClient while a
            // button handler blocks. A hidden map must not supply its proxy to
            // transport, production, trade or research tracking loops.
            Point? proxy=map && !UiTracksPointer && MapCursorToProxy!=null ? MapCursorToProxy(point.X,point.Y) : null;
            return proxy.HasValue ? proxy.Value : PhysicalToLogical(point,map);
        }
        static bool UiTracksPointer { get { return uiMouseButtons != 0 || uiMouseDispatchDepth != 0; } }
        internal static bool WindowTracksPointer(uint flags, IntPtr capture)
        {
            const uint menuOrWindowTracking = 0x02 | 0x04 | 0x08 | 0x10;
            return capture != IntPtr.Zero || (flags & menuOrWindowTracking) != 0;
        }
        internal static bool EdgeScrollInputBlocked()
        {
            if (UiTracksPointer || NativeMapInput.IsTrackingPointer || openPrompts.Count != 0) return true;
            GuiThreadInfo info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            return GetGUIThreadInfo(0, ref info) && WindowTracksPointer(info.Flags, info.Capture);
        }
        static void ResetPointerTracking(uint message)
        {
            if (message != 0x1f && message != 0x215 && message != 0x08 && message != 0x211 && message != 0x212) return;
            // Cancel mode, capture changes, focus changes, and menu entry/exit
            // all end the previous edge hover. Capture can also end without WM_*BUTTONUP.
            uiMouseButtons = 0;
            NativeMapInput.CancelPointerTracking();
            NativeMapRenderer.ResetEdgeHover();
        }
        public static Point GetPhysicalCursor()
        {
            Point point;
            if (!GetCursorPos(out point)) return new Point();
            if (viewWindow != IntPtr.Zero) ScreenToClient(viewWindow, ref point);
            return point;
        }
        static bool FromLogicalClient(IntPtr window, ref Point point)
        {
            if (window == viewWindow) point = LogicalToPhysical(point, Active);
            return ClientToScreen(window, ref point);
        }
        internal static bool HandleMapWheelMessage(IntPtr wp, IntPtr lp)
        {
            // WM_MOUSEWHEEL supplies screen coordinates even when sent to the parent.
            if (viewWindow == IntPtr.Zero || (wp.ToInt32() & MouseButtonMask) != 0) return false;
            Point cursor = new Point { X = unchecked((short)lp.ToInt32()), Y = unchecked((short)(lp.ToInt32() >> 16)) };
            if (!ScreenToClient(viewWindow, ref cursor)) return false;
            PixelRect map = Layout.Map;
            if (resizing || changingMapZoom || InsideMapDraw || NativeMapInput.IsDispatching || UiTracksPointer || openPrompts.Count != 0 ||
                MapZoomChanged == null || !Active || !map.Contains(cursor.X, cursor.Y))
            {
                wheelRemainder = 0;
                return false;
            }

            int delta = unchecked((short)(wp.ToInt32() >> 16));
            wheelRemainder += delta;
            int steps = wheelRemainder / WheelDelta;
            wheelRemainder %= WheelDelta;
            int previous = MapZoomLevel;
            int next = Math.Max(MapZoomGeometry.Native, Math.Min(MapZoomGeometry.Maximum, previous + steps));
            if ((next == MapZoomGeometry.Native && wheelRemainder < 0) ||
                (next == MapZoomGeometry.Maximum && wheelRemainder > 0)) wheelRemainder = 0;
            if (next == previous) return true;

            changingMapZoom = true;
            try
            {
                CancelMapScroll();
                MapZoomLevel = next;
                int x = cursor.X - map.Left, y = cursor.Y - map.Top;
                NativeMapInput.Point offset = NativeMapInput.DisplayedScrollOffset;
                MapZoomChanged(MapZoomGeometry.SourcePixel(x - offset.X, map.Width, previous) - MapZoomGeometry.SourcePixel(x, map.Width, next),
                    MapZoomGeometry.SourcePixel(y - offset.Y, map.Height, previous) - MapZoomGeometry.SourcePixel(y, map.Height, next));
                mapNeedsRedraw = true;
            }
            finally { changingMapZoom = false; }
            // Process the native camera's invalidation before queued presents
            // can draw the map independently of WM_PAINT.
            InvalidateRect(viewWindow, IntPtr.Zero, false);
            UpdateWindow(viewWindow);
            return true;
        }
        static IntPtr ViewProcedure(IntPtr window, uint message, IntPtr wp, IntPtr lp)
        {
            TrackChildDestruction(message, wp, lp);
            ResetPointerTracking(message);
            if(message==PresentMessage) { presentQueued=false; Present(); return IntPtr.Zero; }
            if (message == 0x113 && wp.ToInt32() == MapScrollTimer) { Present(); return IntPtr.Zero; }
            if(HandleHotkey(message,wp,lp)) return IntPtr.Zero;
            if (message == MouseWheelMessage && HandleMapWheelMessage(wp, lp)) return IntPtr.Zero;
            if (message >= 0x200 && message <= 0x209)
                return DispatchViewMouse(window, message, wp, lp);
            // Erase can arrive inside native BeginPaint, before its UI update
            // has completed. The completed WM_PAINT frame covers the client.
            if (message == 0x14) return new IntPtr(1); // WM_ERASEBKGND
            IntPtr result = CallWindowProcA(viewProcedure, window, message, wp, lp);
            if (message == 0xf)
            {
                // Native BeginPaint has validated the update region. Complete
                // any geometry transition on the same game thread afterward.
                EnsureMapFrame();
                Present();
            }
            return result;
        }
        static IntPtr DispatchViewMouse(IntPtr window, uint message, IntPtr wp, IntPtr lp)
        {
            EnsureMapFrame();
            Point point = new Point { X = unchecked((short)lp.ToInt32()), Y = unchecked((short)(lp.ToInt32() >> 16)) };
            bool map = Active;
            int down = NativeMapInput.ButtonPressed(message);
            int up = NativeMapInput.ButtonReleased(message);
            // Some native tracking loops consume the release themselves. Use
            // the current flags and treat every new press as a fresh gesture.
            int held = (NativeMapInput.ReportedButtons(wp.ToInt32()) | up) & ~down;
            uiMouseButtons &= held;
            NativeMapInput.KeepPointerButtons(held);
            if (down != 0) NativeMapRenderer.ResetEdgeHover();
            // The view that received the initial press owns the gesture until
            // release, including nested native mouse polling across the seam.
            if (map && !UiTracksPointer && MapMouseMessage != null && MapMouseMessage(message, wp, point.X, point.Y))
                return IntPtr.Zero;

            uiMouseButtons |= down;
            bool tracking = UiTracksPointer;
            if (tracking) uiMouseDispatchDepth++;
            try
            {
                Point logical = PhysicalToLogical(point, map);
                return CallWindowProcA(viewProcedure, window, message, wp, new IntPtr((logical.Y << 16) | (logical.X & 0xffff)));
            }
            finally
            {
                if (tracking) uiMouseDispatchDepth--;
                uiMouseButtons &= ~up;
            }
        }
        static void CaptureDiagnostics()
        {
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"hd-captures");
            Directory.CreateDirectory(folder);
            string prefix=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            if(uiBitmap!=IntPtr.Zero) using(var image=System.Drawing.Image.FromHbitmap(uiBitmap)) image.Save(prefix+"-ui.png");
            if(mapBitmap!=IntPtr.Zero) using(var image=System.Drawing.Image.FromHbitmap(mapBitmap)) image.Save(prefix+"-map.png");
            using(var frame=new System.Drawing.Bitmap(ClientWidth,ClientHeight,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using(var graphics=System.Drawing.Graphics.FromImage(frame)) {
                IntPtr dc=graphics.GetHdc();try { ComposeFrame(dc,Active); } finally { graphics.ReleaseHdc(dc); }
                frame.Save(prefix+"-frame.png",System.Drawing.Imaging.ImageFormat.Png);
            }
            double[] times=presentTimes.ToArray();Array.Sort(times);
            using(var process=System.Diagnostics.Process.GetCurrentProcess())
                File.WriteAllText(prefix+"-geometry.txt",Layout+Environment.NewLine+NativeMapRenderer.Diagnostics()+Environment.NewLine+
                    String.Format(CultureInfo.InvariantCulture,"generation={0}, dpiScale={1:F3}, presentSamples={2}, presentP50Ms={3:F3}, presentP95Ms={4:F3}, privateBytes={5}, workingSetBytes={6}, gdiHandles={7}, nativeBitmapCopies={8}, nativeBitmapFallbacks={9}",
                        Layout.Generation,dpiScale,times.Length,times.Length==0?0:times[(times.Length-1)/2],times.Length==0?0:times[(int)((times.Length-1)*.95)],
                        process.PrivateMemorySize64,process.WorkingSet64,GetGuiResources(process.Handle,0),bitmapCopies,bitmapFallbacks));
            NativeMapRenderer.Log("Captured diagnostics: "+prefix);
        }
        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process,uint flags);
        public static IntPtr DispatchOriginalMouse(uint message, IntPtr wp, int x, int y)
        {
            if (viewProcedure == IntPtr.Zero || viewWindow == IntPtr.Zero) return IntPtr.Zero;
            return CallWindowProcA(viewProcedure, viewWindow, message, wp, new IntPtr((y << 16) | (x & 0xffff)));
        }
        static IntPtr GameProcedure(IntPtr window, uint message, IntPtr wp, IntPtr lp)
        {
            TrackChildDestruction(message, wp, lp);
            ResetPointerTracking(message);
            if(HandleHotkey(message,wp,lp)) return IntPtr.Zero;
            if (message == MouseWheelMessage && HandleMapWheelMessage(wp, lp)) return IntPtr.Zero;
            WindowPosition incoming = new WindowPosition();
            bool preservePosition = message == 0x46 && lp != IntPtr.Zero;
            if (preservePosition) incoming = (WindowPosition)Marshal.PtrToStructure(lp, typeof(WindowPosition));
            if (message == 0x24 && lp != IntPtr.Zero)
            {
                MinMaxInfo limits = (MinMaxInfo)Marshal.PtrToStructure(lp, typeof(MinMaxInfo));
                Rect min = new Rect { Right = 800, Bottom = 600 }, max = new Rect { Right = 3840, Bottom = 2160 };
                AdjustWindowRectEx(ref min, GameStyle, false, 0); AdjustWindowRectEx(ref max, GameStyle, false, 0);
                limits.MinimumTrack = new Point { X = min.Right - min.Left, Y = min.Bottom - min.Top };
                limits.MaximumTrack = new Point { X = max.Right - max.Left, Y = max.Bottom - max.Top };
                Marshal.StructureToPtr(limits, lp, false);
                return IntPtr.Zero;
            }
            if (message == 5 && wp.ToInt32() != 1) ResizeFromWindow();
            if (message == 0x2e0) ResizeFromWindow(); // WM_DPICHANGED, re-read actual client pixels
            if (message == 0x14) return new IntPtr(1);
            IntPtr result = CallWindowProcA(gameProcedure, window, message, wp, lp);
            // Native fullscreen handlers rewrite WINDOWPOS during user resize.
            // Retain the incoming OS/user request after the original handler.
            if (preservePosition) Marshal.StructureToPtr(incoming, lp, false);
            if (message == 0x82)
            {
                menuEdits.Clear();
                UiTextRenderer.Release();
                ReleaseBacking(ref mapDc, ref mapBitmap, ref mapOldBitmap);
                ReleaseScrollBacking();
                ReleaseBacking(ref uiDc, ref uiBitmap, ref uiOldBitmap);
                ReleaseMapSkin();
                ReleaseMapFrameArt();
                ReleaseBacking(ref frameDc,ref frameBitmap,ref frameOldBitmap);
                viewWindow = gameWindow = IntPtr.Zero;
                viewProcedure = gameProcedure = IntPtr.Zero;
            }
            return result;
        }
        static bool HandleHotkey(uint message,IntPtr wp,IntPtr lp)
        {
            if((message!=0x100 && message!=0x104) || (lp.ToInt32()&0x40000000)!=0) return false;
            int key=wp.ToInt32();
            if(key==0x78) { CaptureDiagnostics();return true; } // F9
            if(key!=0x77 && key!=0x7a) return false;
            if(key==0x77) ReadConfiguration(); else borderless=!borderless; // F8 / F11
            SetWindowLongA(gameWindow,GwlStyle,new IntPtr(unchecked((int)(GameStyle|Visible|ClipChildren))));
            int x,y,w,h;ComputeCenteredFrame(GameStyle,false,0,out x,out y,out w,out h);
            SetWindowPos(gameWindow,IntPtr.Zero,x,y,w,h,NoZOrder|FrameChanged|0x40);
            ResizeFromWindow(true);
            return true;
        }
    }
}
