using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Globalization;
using Imp2Net.Graphics;

namespace Imp2Net
{
    // The original UI remains logical 800x600. Only map-owned rendering uses
    // physical pixels. All addresses below belong to the researched GOG 1.03 image.
    public static class NativeMapRenderer
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void Draw(IntPtr self, IntPtr rect);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void Selection(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void Idle(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void FlashSelection(IntPtr self, int phase);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate byte IsClipEmpty(IntPtr port);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate byte SelectionClip(IntPtr port, IntPtr map, IntPtr bounds);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void InvalidateView(IntPtr self, IntPtr rect, int erase);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void MiniSize(IntPtr self, IntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void Border(IntPtr self, int x, int y);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void ConvertEdgePoint(IntPtr self,IntPtr point);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void SetCamera(IntPtr self, short column, short row, int redraw);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void ScrollMap(IntPtr self, int direction);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void NativeInt(int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void NativePoint(int x,int y);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate byte MiniIndicator(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void CopyBits(IntPtr source, IntPtr destination, IntPtr sr, IntPtr dr, int mode, IntPtr mask);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void TownLabelStyle(int face, int size, int colorStyle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void SeaLabelStyle(int face, int size, int colorStyle, int font);

        static readonly Draw drawHook = OnDraw;
        static readonly CopyBits copyHook = OnMapCopy;
        static readonly CopyBits terrainPreviewCopyHook = OnTerrainPreviewCopy;
        internal const int TerrainPreviewCopySite = 0x543b74, CopyBitsTarget = 0x404e8f;
        static readonly Idle focusHook = OnFocus, transparentHook = OnTransparent;
        static readonly FlashSelection flashHook = OnFlashSelection;
        static readonly SelectionClip selectionClipHook = OnSelectionClip;
        static readonly InvalidateView animationInvalidateHook = OnAnimationInvalidate;
        internal static readonly int[] AnimationInvalidateSites = { 0x4b7dfc, 0x4b8285, 0x4b84a0 };
        internal const int AnimationInvalidateTarget = 0x408a49, FlashSelectionAddress = 0x609e00;
        internal static readonly byte[] FlashSelectionSignature = { 0x8a, 0x44, 0x24, 0x04, 0x8b, 0x11 };
        internal const int SelectionClipSite = 0x60a00c, SelectionClipTarget = 0x40113b;
        internal static readonly byte[] SelectionClipContinuation = { 0x83, 0xc4, 4, 0x84, 0xc0, 0x0f, 0x85, 0x9b, 0, 0, 0 };
        const int SelectionPhaseOffset = 0x78;
        static readonly MiniSize miniHook = OnMiniSize;
        static readonly Draw miniDrawHook=OnMiniDraw;
        static readonly MiniIndicator miniIndicatorHook=OnMiniIndicator;
        static readonly Border borderHook=OnBorder;
        static readonly ConvertEdgePoint edgePointHook=OnEdgePoint;
        static readonly SetCamera capitalCameraHook = OnCapitalCamera;
        static readonly ScrollMap scrollMapHook = OnScrollMap;
        internal static readonly int[] ScrollMapSlots = { 0x703b1c, 0x703dac, 0x70403c };
        internal const int ScrollMapTarget = 0x406fdc;
        internal const int TownLabelStyleTarget = 0x403d28, SeaLabelStyleTarget = 0x401a8c, SeaLabelColorTarget = 0x4029aa;
        internal const int SeaLabelStyleSite = 0x55d74e, SeaLabelColorSite = 0x55d764;
        internal static readonly int[] TownLabelStyleSites = { 0x55ef32, 0x55f107 };
        static readonly TownLabelStyle townLabelStyleHook = SetTownLabelStyle;
        static readonly SeaLabelStyle seaLabelStyleHook = SetSeaLabelStyle;
        static readonly NativeInt seaLabelColorHook = SetSeaLabelColor;
        static TownLabelStyle originalTownLabelStyle;
        static SeaLabelStyle originalSeaLabelStyle;
        static NativeInt originalSeaLabelColor;
        static ConvertEdgePoint originalEdgePoint;
        static SetCamera originalCapitalCamera, baseCamera;
        static ScrollMap originalScrollMap;
        const int SetCameraSlot = 0x218;
        static IntPtr edgePointTarget;
        static EdgeScrollDwell edgeHover;
        static readonly Dictionary<int, Selection> selections = new Dictionary<int, Selection>();
        static readonly List<Delegate> roots = new List<Delegate>();
        static Draw originalDraw;
        static Idle originalFocus, originalTransparent;
        static FlashSelection originalFlash;
        static IsClipEmpty originalSelectionClip;
        static InvalidateView originalInvalidate;
        static MiniSize originalMini;
        static Draw originalMiniDraw;
        static CopyBits originalCopy;
        static Border originalBorder;
        static NativeInt borderColor, foreColor;
        static NativeInt backColor;
        static NativePoint moveTo,lineTo;
        static IntPtr active, mini;
        static IntPtr animationMap;
        static Rect animationDirty;
        static bool selectionNeedsRedraw;
        static IntPtr rectangle = Marshal.AllocHGlobal(16);
        static bool installed, drawing, sizeDirty = true;
        internal static bool InsideNativeCameraMove { get; private set; }
        static bool drawingScrollCoverage;
        static int scrollCameraX, scrollCameraY;
        static bool restoringTerrain;
        static long terrainRestores,terrainRestoreMisses,animationPaints,selectionFlashes;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void ProjectTile(int tile,IntPtr camera,IntPtr y,IntPtr x,int divisor);
        static ProjectTile project;
        static int width = 576, height = 512;
        public static int MapWidth { get { return width; } }
        public static int MapHeight { get { return height; } }
        public static IntPtr ActiveMap { get { return active; } }
        public static long Frames { get; private set; }
        static readonly Queue<double> drawTimes = new Queue<double>();
        public static string Diagnostics()
        {
            double[] times=drawTimes.ToArray(); Array.Sort(times);
            return String.Format(CultureInfo.InvariantCulture,"frames={0}, recentDrawSamples={1}, drawP50Ms={2:F3}, drawP95Ms={3:F3}, camera=({4},{5}), terrainRestores={6}, terrainRestoreMisses={7}, terrainRestoreErrors={8}, animationPaints={9}, selectionFlashes={10}, mapTextScale={11:F3}, mapZoom={12:F2}, nativeViewport={13}x{14}",
                Frames,times.Length,times.Length==0?0:times[(times.Length-1)/2],times.Length==0?0:times[(int)((times.Length-1)*.95)],
                active==IntPtr.Zero?0:Marshal.ReadInt32(active,0x64),active==IntPtr.Zero?0:Marshal.ReadInt32(active,0x68),terrainRestores,terrainRestoreMisses,Imp2Net.Graphics.NativeMapCache.RegenerationErrors,animationPaints,selectionFlashes,WindowedMapBridge.MapTextScale,
                WindowedMapBridge.MapZoomLevel / (double)MapZoomGeometry.Native, width, height);
        }

        public static void Log(string value)
        {
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "windowed-map.log"),
                DateTime.Now.ToString("HH:mm:ss.fff ") + value + Environment.NewLine); } catch { }
        }

        public static bool IsActive()
        {
            return active != IntPtr.Zero && NativeMapInput.IsActiveMapVisible;
        }

        public static void Initialize()
        {
            if (installed) return;
            NativePatch.Require(0x55d070, new byte[] { 0x64,0xa1,0,0,0,0,0x6a,0xff });
            NativePatch.Require(0x49435a, new byte[] { 0x0f,0x94,0xc1 });
            NativePatch.Require(0x532eac, new byte[] { 0xa1,0x88,0xbc,0x75,0,0xba,0xc0,0xff,0xff,0xff,0x89,0x44,0x24,8,
                0xa1,0x8c,0xbc,0x75,0,0x83,0xc0,0x40,0x89,0x54,0x24,0,0x89,0x44,0x24,0x0c });
            foreach (int slot in new int[] { 0x703a14,0x703ca4,0x703f34 })
                NativePatch.Require(slot, BitConverter.GetBytes(0x409ade));
            NativePatch.RequireCall(0x55d889, CopyBitsTarget);
            NativePatch.RequireCall(TerrainPreviewCopySite, CopyBitsTarget);
            NativePatch.RequireCall(0x55d800, 0x4028a1);
            NativePatch.Require(0x4b6ce8,new byte[]{0xff,0x90,0x48,1,0,0});
            NativePatch.Require(0x55af3b, new byte[] { 0x2b,0x15,0x48,0xc0,0x75,0 });
            NativePatch.Require(0x703da8, BitConverter.GetBytes(0x40320b));
            foreach (int slot in ScrollMapSlots) NativePatch.Require(slot, BitConverter.GetBytes(ScrollMapTarget));
            NativePatch.Require(0x40a2ae, NativePatch.Branch(0xe9, 0x40a2ae, 0x55aa30));
            NativePatch.Require(0x71186c,BitConverter.GetBytes(0x402f6d));
            NativePatch.Require(FlashSelectionAddress, FlashSelectionSignature);
            NativePatch.RequireCall(SelectionClipSite, SelectionClipTarget);
            NativePatch.Require(SelectionClipSite + 5, SelectionClipContinuation);
            foreach (int site in AnimationInvalidateSites) NativePatch.RequireCall(site, AnimationInvalidateTarget);
            foreach (int site in TownLabelStyleSites) NativePatch.RequireCall(site, TownLabelStyleTarget);
            NativePatch.RequireCall(SeaLabelStyleSite, SeaLabelStyleTarget);
            NativePatch.RequireCall(SeaLabelColorSite, SeaLabelColorTarget);
            byte[] miniIndicatorBytes={0xa0,0x64,1,0x75,0,0x66,0x8b,0x9e,0x94,0,0,0,0x84,0xc0};
            NativePatch.Require(0x60efc0,miniIndicatorBytes);
            RequireGeometry();
            // A maximum-sized guarded tactical target is allocated once by the
            // original engine and reused across resize. No live GWorld is freed.
            NativePatch.Write(0x532eac, new byte[] { 0xba,0xc0,0xff,0xff,0xff,0x89,0x54,0x24,0,
                0x89,0x54,0x24,4,0xc7,0x44,0x24,8,0,0x0f,0,0,0xc7,0x44,0x24,0x0c,0xb0,8,0,0,0x90 });
            // Ask DirectDraw for DDSCL_NORMAL; never switch the desktop mode.
            NativePatch.Write(0x49435a, new byte[] { 0x31,0xc9,0x90 });
            originalDraw = (Draw)Marshal.GetDelegateForFunctionPointer((IntPtr)0x409ade, typeof(Draw));
            originalCopy = (CopyBits)Marshal.GetDelegateForFunctionPointer((IntPtr)CopyBitsTarget, typeof(CopyBits));
            project=(ProjectTile)Marshal.GetDelegateForFunctionPointer((IntPtr)0x4050dd,typeof(ProjectTile));
            originalBorder=(Border)Marshal.GetDelegateForFunctionPointer((IntPtr)0x4028a1,typeof(Border));
            borderColor=(NativeInt)Marshal.GetDelegateForFunctionPointer((IntPtr)0x4010f5,typeof(NativeInt));
            foreColor=(NativeInt)Marshal.GetDelegateForFunctionPointer((IntPtr)0x4067f8,typeof(NativeInt));
            backColor=(NativeInt)Marshal.GetDelegateForFunctionPointer((IntPtr)0x402379,typeof(NativeInt));
            originalTownLabelStyle = (TownLabelStyle)Marshal.GetDelegateForFunctionPointer((IntPtr)TownLabelStyleTarget, typeof(TownLabelStyle));
            originalSeaLabelStyle = (SeaLabelStyle)Marshal.GetDelegateForFunctionPointer((IntPtr)SeaLabelStyleTarget, typeof(SeaLabelStyle));
            originalSeaLabelColor = (NativeInt)Marshal.GetDelegateForFunctionPointer((IntPtr)SeaLabelColorTarget, typeof(NativeInt));
            moveTo=(NativePoint)Marshal.GetDelegateForFunctionPointer((IntPtr)0x408e13,typeof(NativePoint));
            lineTo=(NativePoint)Marshal.GetDelegateForFunctionPointer((IntPtr)0x403323,typeof(NativePoint));
            originalMiniDraw=(Draw)Marshal.GetDelegateForFunctionPointer((IntPtr)0x402f6d,typeof(Draw));
            NativePatch.Pointer(0x71186c,miniDrawHook);
            NativePatch.ConditionalEsiBlock(0x60efc0,miniIndicatorBytes,miniIndicatorHook,0x60f073);
            foreach (int slot in new int[] { 0x703a14,0x703ca4,0x703f34 }) NativePatch.Pointer(slot, drawHook);
            NativePatch.Write(0x55d889, NativePatch.Branch(0xe8, 0x55d889, Marshal.GetFunctionPointerForDelegate(copyHook).ToInt32()));
            NativePatch.Write(TerrainPreviewCopySite, NativePatch.Branch(0xe8, TerrainPreviewCopySite, Marshal.GetFunctionPointerForDelegate(terrainPreviewCopyHook).ToInt32()));
            NativePatch.Write(0x55d800,NativePatch.Branch(0xe8,0x55d800,Marshal.GetFunctionPointerForDelegate(borderHook).ToInt32()));
            byte[] edgeCall=new byte[6];
            Array.Copy(NativePatch.Branch(0xe8,0x4b6ce8,Marshal.GetFunctionPointerForDelegate(edgePointHook).ToInt32()),edgeCall,5);
            edgeCall[5]=0x90;NativePatch.Write(0x4b6ce8,edgeCall);
            // TCitySiteView builds country limits once. Store both trailing
            // limits at native size (9 columns, 8 rows) so resizing can
            // recompute from the same country extent on each camera request.
            NativePatch.Write(0x55af3b, new byte[] { 0x83,0xea,9,0x90,0x90,0x90 });
            originalCapitalCamera = (SetCamera)Marshal.GetDelegateForFunctionPointer((IntPtr)0x40320b, typeof(SetCamera));
            baseCamera = (SetCamera)Marshal.GetDelegateForFunctionPointer((IntPtr)0x40a2ae, typeof(SetCamera));
            NativePatch.Pointer(0x703da8, capitalCameraHook);
            originalScrollMap = (ScrollMap)Marshal.GetDelegateForFunctionPointer((IntPtr)ScrollMapTarget, typeof(ScrollMap));
            foreach (int slot in ScrollMapSlots) NativePatch.Pointer(slot, scrollMapHook);
            // Keep the distinct Old/New World selection implementations.
            int[] selectionSlots = { 0x703ab8,0x703d48,0x703fd8 };
            int[] selectionTargets = { 0x402009,0x403616,0x402009 };
            for (int i = 0; i < selectionSlots.Length; i++)
            {
                int index = i;
                NativePatch.Require(selectionSlots[i], BitConverter.GetBytes(selectionTargets[i]));
                selections[index] = (Selection)Marshal.GetDelegateForFunctionPointer((IntPtr)selectionTargets[i], typeof(Selection));
                Selection callback = delegate(IntPtr map) { OnSelection(map, index); };
                roots.Add(callback); NativePatch.Pointer(selectionSlots[i], callback);
            }
            originalFocus = (Idle)Marshal.GetDelegateForFunctionPointer(NativePatch.Trampoline(0x4b86e0,
                new byte[] { 0x64,0xa1,0,0,0,0 }, focusHook), typeof(Idle));
            originalTransparent = (Idle)Marshal.GetDelegateForFunctionPointer(NativePatch.Trampoline(0x4b8c10,
                new byte[] { 0x6a,0xff,0x68,0xf8,0x3c,0x6d,0 }, transparentHook), typeof(Idle));
            originalFlash = (FlashSelection)Marshal.GetDelegateForFunctionPointer(NativePatch.Trampoline(FlashSelectionAddress,
                FlashSelectionSignature, flashHook), typeof(FlashSelection));
            originalSelectionClip = (IsClipEmpty)Marshal.GetDelegateForFunctionPointer((IntPtr)SelectionClipTarget, typeof(IsClipEmpty));
            InstallSelectionClipHook(SelectionClipSite, SelectionClipTarget);
            originalInvalidate = (InvalidateView)Marshal.GetDelegateForFunctionPointer((IntPtr)AnimationInvalidateTarget, typeof(InvalidateView));
            foreach (int site in AnimationInvalidateSites)
                NativePatch.Write(site, NativePatch.Branch(0xe8, site, Marshal.GetFunctionPointerForDelegate(animationInvalidateHook).ToInt32()));
            foreach (int site in TownLabelStyleSites)
                NativePatch.Write(site, NativePatch.Branch(0xe8, site, Marshal.GetFunctionPointerForDelegate(townLabelStyleHook).ToInt32()));
            NativePatch.Write(SeaLabelStyleSite, NativePatch.Branch(0xe8, SeaLabelStyleSite, Marshal.GetFunctionPointerForDelegate(seaLabelStyleHook).ToInt32()));
            NativePatch.Write(SeaLabelColorSite, NativePatch.Branch(0xe8, SeaLabelColorSite, Marshal.GetFunctionPointerForDelegate(seaLabelColorHook).ToInt32()));
            originalMini = (MiniSize)Marshal.GetDelegateForFunctionPointer(NativePatch.Trampoline(0x60ecd0,
                new byte[] { 0x8b,0x44,0x24,4,0x8b,0x10 }, miniHook), typeof(MiniSize));
            WindowedMapBridge.MapActive = IsActive;
            WindowedMapBridge.SizeChanged = Resize;
            WindowedMapBridge.MapZoomChanged = ApplyMapZoom;
            WindowedMapBridge.RenderMap = Redraw;
            WindowedMapBridge.RenderMapAnimations = FinishMapFrame;
            Imp2Net.Graphics.NativeMapCache.EnsureTerrain=EnsureTerrain;
            NativeMapInput.MapDestroyed = delegate(IntPtr map) {
                if (animationMap == map) animationMap = IntPtr.Zero;
                if (active == map) { active = IntPtr.Zero; mini = IntPtr.Zero; selectionNeedsRedraw = false; WindowedMapBridge.CancelMapScroll(); }
            };
            Resize(WindowedMapBridge.ClientWidth, WindowedMapBridge.ClientHeight);
            installed = true;
            Log("Native map renderer installed; bounded 3840x2160 presentation, native 64px tile pitch.");
        }

        internal static int ScaleMapLabelSize(int size, double scale)
        {
            return size > 0 ? (int)Math.Round(size * scale, MidpointRounding.AwayFromZero) : size;
        }

        // The native paths measure and center each label after selecting its font.
        static void SetTownLabelStyle(int face, int size, int colorStyle)
        {
            if (WindowedMapBridge.InsideMapDraw) size = ScaleMapLabelSize(size, WindowedMapBridge.MapTextScale);
            originalTownLabelStyle(face, size, colorStyle);
        }

        static void SetSeaLabelStyle(int face, int size, int colorStyle, int font)
        {
            if (WindowedMapBridge.InsideMapDraw) size = ScaleMapLabelSize(size, WindowedMapBridge.MapTextScale);
            originalSeaLabelStyle(face, size, colorStyle, font);
        }

        static void SetSeaLabelColor(int paletteIndex)
        {
            if (WindowedMapBridge.InsideMapDraw && WindowedMapBridge.MapTextScale > 1)
                foreColor(0xe8de9b); // COLORREF for RGB(155, 222, 232).
            else
                originalSeaLabelColor(paletteIndex);
        }

        static void RequireGeometry()
        {
            NativePatch.Require(0x55a753, new byte[] { 0x66,0x81,0xf9,0x40,2 });
            NativePatch.Require(0x55a75a, new byte[] { 0x66,0x3d,0,2 });
            NativePatch.Require(0x55aa9b, new byte[] { 0x66,0x83,0xf9,0x34 });
            NativePatch.Require(0x55aaa1, new byte[] { 0xb9,0x34,0,0,0 });
            NativePatch.Require(0x55a8a2, new byte[] { 0x83,0xc0,0xfc });
            NativePatch.Require(0x55a95a, new byte[] { 0x83,0xc6,4 });
            foreach (int address in new int[] {0x55aaee,0x55a8da})
                NativePatch.Require(address, BitConverter.GetBytes(address == 0x55aaee ? 576 : 575));
            foreach (int address in new int[] {0x55aaf6,0x55a8e2})
                NativePatch.Require(address, BitConverter.GetBytes(address == 0x55aaf6 ? 512 : 511));
            NativePatch.Require(0x55ab1a, BitConverter.GetBytes(640));
            NativePatch.Require(0x55ab1f, BitConverter.GetBytes(576));
            NativePatch.Require(SeaZoneLineAddress + 0x42, new byte[] { 0x66, 0x83, 0xf9, 18 });
            NativePatch.Require(SeaZoneLineAddress + 0x48, new byte[] { 0x66, 0x83, 0xff, 18 });
            NativePatch.Require(SeaZoneLineAddress + 0x62, new byte[] { 0x66, 0x3d, 8, 0 });
            NativePatch.Require(SeaZoneLineAddress + 0x68, new byte[] { 0x66, 0x83, 0xfe, 8 });
        }

        internal const int SeaZoneLineAddress = 0x561d70;
        internal static void ResizeSeaZoneLines(int routine, int mapWidth, int mapHeight)
        {
            // DrawSeaZoneBorders uses half-tile X coordinates and full-tile Y coordinates.
            // Its endpoint culls used 18 by 8 even after the map grew beyond 576x512.
            byte maxColumn = (byte)((mapWidth + 31) / 32), maxRow = (byte)((mapHeight + 63) / 64);
            NativePatch.Write(routine + 0x45, new byte[] { maxColumn });
            NativePatch.Write(routine + 0x4b, new byte[] { maxColumn });
            NativePatch.Write(routine + 0x64, new byte[] { maxRow });
            NativePatch.Write(routine + 0x6b, new byte[] { maxRow });
        }

        public static void Resize(int clientWidth, int clientHeight)
        {
            UpdateMapViewport();
        }

        static void UpdateMapViewport()
        {
            PixelRect bounds = WindowedMapBridge.Layout.Map;
            int zoom = WindowedMapBridge.MapZoomLevel;
            width = MapZoomGeometry.NativeExtent(bounds.Width, zoom);
            height = MapZoomGeometry.NativeExtent(bounds.Height, zoom);
            NativeMapInput.SetMapBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height, zoom);
            NativePatch.Write(0x55a756, BitConverter.GetBytes((short)width));
            NativePatch.Write(0x55a75c, BitConverter.GetBytes((short)height));
            byte lastRow = (byte)LastCameraRow(height);
            NativePatch.Write(0x55aa9e, new byte[] { lastRow });
            NativePatch.Write(0x55aaa2, BitConverter.GetBytes((int)lastRow));
            byte halfRows = (byte)(height / 128);
            NativePatch.Write(0x55a8a4, new byte[] { unchecked((byte)-halfRows) });
            NativePatch.Write(0x55a95c, new byte[] { halfRows });
            NativePatch.Write(0x55aaee, BitConverter.GetBytes(width));
            NativePatch.Write(0x55aaf6, BitConverter.GetBytes(height));
            NativePatch.Write(0x55a8da, BitConverter.GetBytes(width - 1));
            NativePatch.Write(0x55a8e2, BitConverter.GetBytes(height - 1));
            NativePatch.Write(0x55ab1a, BitConverter.GetBytes(width + 64));
            NativePatch.Write(0x55ab1f, BitConverter.GetBytes(height + 64));
            ResizeSeaZoneLines(SeaZoneLineAddress, width, height);
            sizeDirty = true;
            Log("Viewport " + width + "x" + height + "; last camera row=" + lastRow);
        }

        static void ApplyMapZoom(int sourceDeltaX, int sourceDeltaY)
        {
            UpdateMapViewport();
            Marshal.WriteInt32((IntPtr)0x75c048, width / 64);
            // The native camera setter repaints before it moves the animator.
            // Paint once after both are in the new viewport instead.
            InsideNativeCameraMove = true;
            try { MoveCameraForZoom(active, sourceDeltaX, sourceDeltaY); }
            finally { InsideNativeCameraMove = false; }
        }

        internal static void MoveCameraForZoom(IntPtr map, int sourceDeltaX, int sourceDeltaY)
        {
            short column = MapZoomGeometry.AnchoredCameraTile(Marshal.ReadInt32(map, 0x64), sourceDeltaX);
            short row = MapZoomGeometry.AnchoredCameraTile(Marshal.ReadInt32(map, 0x68), sourceDeltaY);
            // Use the view's setter so country limits, world wrapping, and
            // animation positions follow the same rules as native panning.
            IntPtr target = Marshal.ReadIntPtr(Marshal.ReadIntPtr(map), SetCameraSlot);
            var setCamera = (SetCamera)Marshal.GetDelegateForFunctionPointer(target, typeof(SetCamera));
            setCamera(map, column, row, 1);
        }

        static int LastCameraRow(int viewportHeight)
        { return Math.Max(0, (3840 - viewportHeight) / 64); }

        internal static void ClampResizedCamera(IntPtr map)
        {
            int lastRow = LastCameraRow(height);
            if (Marshal.ReadInt32(map, 0x68) <= lastRow * 64) return;

            // The native setter moves the animator's local rectangles by the
            // camera delta and rebuilds its retention bounds for this viewport.
            short column = (short)(Marshal.ReadInt32(map, 0x64) / 64);
            baseCamera(map, column, (short)lastRow, 0);
        }

        public static void Redraw()
        {
            if (!drawing && IsActive()) OnDraw(active, rectangle);
        }

        // The root still dispatches the logical 800x600 UI. Leaving the map
        // child enlarged between draws makes it cover the logical sidebar and
        // steal its clicks. Native map rendering alone needs the larger extent.
        internal static IDisposable UseNativeMapBounds(IntPtr map)
        { return new MapBoundsScope(map,width,height); }
        sealed class MapBoundsScope : IDisposable
        {
            readonly IntPtr map;
            readonly int oldWidth,oldHeight;
            bool disposed;
            internal MapBoundsScope(IntPtr map,int w,int h)
            {
                this.map=map;oldWidth=Marshal.ReadInt32(map,0x34);oldHeight=Marshal.ReadInt32(map,0x38);
                Marshal.WriteInt32(map,0x34,w);Marshal.WriteInt32(map,0x38,h);
            }
            public void Dispose() {
                if(disposed)return;disposed=true;
                Marshal.WriteInt32(map,0x34,oldWidth);Marshal.WriteInt32(map,0x38,oldHeight);
            }
        }

        static int EnsureTerrain(IntPtr map,int tile)
        {
            if(restoringTerrain || drawing || map!=active || tile<0 || tile>=6480) return -1;
            IntPtr scratch=Marshal.AllocHGlobal(24);
            restoringTerrain=true;
            try
            {
                ProjectForTerrain(map,tile,scratch);
                int x=Marshal.ReadInt16(scratch),y=Marshal.ReadInt16(scratch,2);
                // A native tile draw needs neighboring coverage. This bounded
                // 128px area is comfortably below the 110-entry cache capacity.
                Rect region=new Rect { Left=Math.Max(0,x-32),Top=Math.Max(0,y),Right=Math.Min(width,x+96),Bottom=Math.Min(height,y+128) };
                if(region.Right<=region.Left || region.Bottom<=region.Top) return -1;
                Marshal.StructureToPtr(region,IntPtr.Add(scratch,8),false);
                WindowedMapBridge.BeginMapDraw();
                try { DrawMapRegion(map, IntPtr.Add(scratch, 8)); }
                finally { WindowedMapBridge.EndMapDraw(); }
                IntPtr world=Marshal.ReadIntPtr((IntPtr)0x7606f4),tiles=Marshal.ReadIntPtr(world,0x10);
                int slot=Marshal.ReadByte(tiles,tile*40+0x13);
                if(slot<110 && Marshal.ReadInt16(map,0x8a+slot*8)==tile) { terrainRestores++;return slot; }
                terrainRestoreMisses++;return -1;
            }
            finally { restoringTerrain=false;Marshal.FreeHGlobal(scratch); }
        }
        internal static void ProjectForTerrain(IntPtr map,int tile,IntPtr xy)
        {
            // Native 0x54F680 writes vertical output first, horizontal second.
            project(tile,IntPtr.Add(map,0x64),IntPtr.Add(xy,2),xy,1);
        }

        static void OnDraw(IntPtr map, IntPtr dirty)
        {
            if (NativeMapInput.IsParkedMapView(map)) return;
            if (drawing) { originalDraw(map, dirty); return; }
            if (InsideNativeCameraMove && map == active) return;
            if (WindowedMapBridge.IsMapScrolling &&
                (map != active || CameraX(map) != scrollCameraX || CameraY(map) != scrollCameraY))
                WindowedMapBridge.CancelMapScroll();
            DrawFullMap(map, new Rect { Right = width, Bottom = height });
        }

        static void DrawFullMap(IntPtr map, Rect full)
        {
            active = map;
            animationMap = IntPtr.Zero; // A full draw already contains the current animation frames.
            NativeMapInput.SetActiveMap(map);
            Marshal.WriteInt32((IntPtr)0x75c048, width / 64);
            if (sizeDirty && Marshal.ReadIntPtr((IntPtr)0x7606f4) != IntPtr.Zero)
            {
                sizeDirty = false;
                ClampResizedCamera(map);
                if (mini != IntPtr.Zero) UpdateMini(mini);
            }
            Marshal.StructureToPtr(full, rectangle, false);
            drawing = true;
            long start=Stopwatch.GetTimestamp();
            WindowedMapBridge.BeginMapDraw();
            try { DrawMapRegion(map, rectangle); Frames++;WindowedMapBridge.MapFrameReady(drawingScrollCoverage); }
            finally { WindowedMapBridge.EndMapDraw(); drawing = false;
                drawTimes.Enqueue((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                if(drawTimes.Count>600) drawTimes.Dequeue(); }
        }

        // Native half-tile panning also offsets the final source rectangle.
        static int CameraX(IntPtr map) { return Marshal.ReadInt32(map, 0x64) + 32 * Marshal.ReadInt32((IntPtr)0x75c050); }
        static int CameraY(IntPtr map) { return Marshal.ReadInt32(map, 0x68) + 32 * Marshal.ReadInt32((IntPtr)0x75c04c); }

        static void OnScrollMap(IntPtr map, int direction)
        {
            if (map != active || !IsActive() || drawing || InsideNativeCameraMove || !WindowedMapBridge.PrepareMapScroll() ||
                (WindowedMapBridge.UsesLegacyMapFrame(WindowedMapBridge.Layout) && !WindowedMapBridge.EnsureMapFrameArt()))
            {
                originalScrollMap(map, direction);
                return;
            }

            WindowedMapBridge.CancelMapScroll();
            int previousX = CameraX(map), previousY = CameraY(map);
            InsideNativeCameraMove = true;
            try { originalScrollMap(map, direction); }
            finally { InsideNativeCameraMove = false; }
            if (map != active || !IsActive()) return;

            scrollCameraX = CameraX(map); scrollCameraY = CameraY(map);
            int dx = MapScrollGeometry.WrappedDelta(scrollCameraX, previousX), dy = scrollCameraY - previousY;
            if (dx == 0 && dy == 0) { WindowedMapBridge.RequestPresent(); return; }
            if (Math.Abs(dx) > MapScrollGeometry.Guard || Math.Abs(dy) > MapScrollGeometry.Guard)
            {
                DrawFullMap(map, new Rect { Right = width, Bottom = height });
                return;
            }

            // Draw the union of the old and new viewports after the native
            // camera and animator have both moved. This includes diagonal corners.
            drawingScrollCoverage = true;
            try
            {
                PixelRect coverage = MapScrollGeometry.Coverage(width, height, dx, dy);
                DrawFullMap(map, new Rect { Left = coverage.Left, Top = coverage.Top, Right = coverage.Right, Bottom = coverage.Bottom });
            }
            finally { drawingScrollCoverage = false; }
            WindowedMapBridge.AnimateMapScroll(dx, dy);
        }

        static void OnTerrainPreviewCopy(IntPtr source, IntPtr destination, IntPtr sourceRect, IntPtr destinationRect, int mode, IntPtr mask)
        {
            // A tile without a preview can yield (-64,0)-(0,64) in the atlas.
            // The dialog has already painted its background, so skip that copy.
            Rect preview = (Rect)Marshal.PtrToStructure(sourceRect, typeof(Rect));
            if (preview.Left >= 0 && preview.Top >= 0) originalCopy(source, destination, sourceRect, destinationRect, mode, mask);
        }

        static void OnMapCopy(IntPtr source, IntPtr destination, IntPtr sourceRect, IntPtr destinationRect, int mode, IntPtr mask)
        {
            // CopyBits takes PixMap handles. The native bitmap owns its pitch,
            // masks and orientation; keep its original raw-DIB path as fallback.
            IntPtr dib = Marshal.ReadIntPtr(source, 0x1c);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("Map pixmap has no native DIB.");
            IntPtr bits = Marshal.ReadIntPtr(dib, 0x0c), bmi = Marshal.ReadIntPtr(dib, 0x10);
            Rect sr = (Rect)Marshal.PtrToStructure(sourceRect, typeof(Rect));
            Rect dr = (Rect)Marshal.PtrToStructure(destinationRect, typeof(Rect));
            // Native DIB +8 owns the actual HBITMAP. Selecting it briefly and
            // BitBlt-ing avoids StretchDIBits' expensive 16-to-32 conversion path.
            if(!WindowedMapBridge.PresentNativeMapBitmap(Marshal.ReadIntPtr(dib,8),sr.Left,sr.Top,sr.Right-sr.Left,sr.Bottom-sr.Top,10+dr.Left,58+dr.Top,drawingScrollCoverage))
                WindowedMapBridge.PresentNativeMapDib(bits,bmi,sr.Left,sr.Top,sr.Right-sr.Left,sr.Bottom-sr.Top,10+dr.Left,58+dr.Top,drawingScrollCoverage);
        }
        // REA map-frame-body: 0x60A240 copies two masked 58x512 frame
        // strips from world+0x314. Its right offset is permanently 518.
        // Only replace the map Draw call; unrelated frame consumers retain it.
        static void OnBorder(IntPtr self,int x,int y)
        {
            if(WindowedMapBridge.UsesLegacyMapFrame(WindowedMapBridge.Layout) && !drawingScrollCoverage && !WindowedMapBridge.IsMapScrolling)
            { originalBorder(self,x,y); return; }
            if (WindowedMapBridge.EnsureMapFrameArt()) return;
            IntPtr resources=Marshal.ReadIntPtr((IntPtr)0x75a650);
            IntPtr source=IntPtr.Add(Marshal.ReadIntPtr(resources,0x314),4);

            // Keep the native caps if the original artwork cannot be loaded.
            // Only the left strip has a plain shaft through its middle.
            IntPtr destination=IntPtr.Add(Marshal.ReadIntPtr((IntPtr)0x759f90),4);
            IntPtr rects=Marshal.AllocHGlobal(32);
            borderColor(253); foreColor(0);
            try
            {
                for(int side=0;side<2;side++)
                {
                    int sx=side*58,dx=x+(side==0?0:width-58);
                    BorderPiece(source,destination,rects,sx,0,dx,y,64);
                    if (side == 0)
                        for (int offset = 64; offset < height - 60; offset += 64)
                            BorderPiece(source, destination, rects, sx, 160, dx, y + offset, Math.Min(64, height - 60 - offset));
                    BorderPiece(source,destination,rects,sx,452,dx,y+height-60,60);
                }
            }
            finally { borderColor(255); Marshal.FreeHGlobal(rects); }
        }
        static void BorderPiece(IntPtr source,IntPtr destination,IntPtr rects,int sx,int sy,int dx,int dy,int h)
        {
            Marshal.StructureToPtr(new Rect{Left=sx,Top=sy,Right=sx+58,Bottom=sy+h},rects,false);
            Marshal.StructureToPtr(new Rect{Left=dx,Top=dy,Right=dx+58,Bottom=dy+h},IntPtr.Add(rects,16),false);
            originalCopy(source,destination,rects,IntPtr.Add(rects,16),36,IntPtr.Zero);
        }

        static void OnSelection(IntPtr map, int index)
        {
            WindowedMapBridge.BeginMapDraw();
            try { using(UseNativeMapBounds(map)) selections[index](map); }
            finally { WindowedMapBridge.EndMapDraw(); }
        }
        static void OnCapitalCamera(IntPtr map, short column, short row, int redraw)
        {
            int minColumn = Marshal.ReadInt32(map, 0x40c), lastColumn = Marshal.ReadInt32(map, 0x410);
            int minRow = Marshal.ReadInt32(map, 0x414), lastRow = Marshal.ReadInt32(map, 0x418);
            // Each native minimum is the first owned tile minus one, and
            // each trailing limit at native size is the last owned tile minus six.
            if (minColumn > lastColumn + 5 || minRow > lastRow + 5)
            {
                originalCapitalCamera(map, column, row, redraw);
                return;
            }
            IntPtr world = Marshal.ReadIntPtr((IntPtr)0x7606f4);
            int period = Marshal.ReadByte(world, 0x7e04) == 0 ? 108 : 0;
            column = (short)ClampCapitalCameraAxis(column, minColumn, lastColumn, width, 9, period);
            row = (short)ClampCapitalCameraAxis(row, minRow, lastRow, height, 8, 0);
            baseCamera(map, column, row, redraw);
        }
        internal static int ClampCapitalCameraAxis(int requested, int leading, int nativeTrailing, int pixels, int nativeTiles, int period)
        {
            int trailing = nativeTrailing + nativeTiles - (pixels + 63) / 64;
            // If the viewport covers the country on this axis, either alignment
            // keeps it visible. Allow the origins between them in both directions.
            int low = Math.Min(leading, trailing), high = Math.Max(leading, trailing);
            int clamped = Math.Max(low, Math.Min(high, requested));
            if (period == 0 || clamped == requested) return clamped;
            int acrossSeam = requested < low ? requested + period : requested - period;
            int seamClamped = Math.Max(low, Math.Min(high, acrossSeam));
            return Math.Abs(seamClamped - acrossSeam) < Math.Abs(clamped - requested) ? seamClamped : clamped;
        }
        // Native root autoscroll (0x4B6C60) first checks modal/focus state,
        // converts a temporary point, tests a 4px boundary, then throttles and
        // invokes the original directional scroll. Adapt only that temporary
        // point; keep the native guards, direction flags and camera behavior.
        internal static void ResetEdgeHover() { edgeHover = new EdgeScrollDwell(); }

        static void OnEdgePoint(IntPtr view,IntPtr point)
        {
            IntPtr target=Marshal.ReadIntPtr(Marshal.ReadIntPtr(view),0x148);
            if(target!=edgePointTarget) {
                originalEdgePoint=(ConvertEdgePoint)Marshal.GetDelegateForFunctionPointer(target,typeof(ConvertEdgePoint));
                edgePointTarget=target;
            }
            originalEdgePoint(view,point);
            bool detail = IsActive();
            if ((!detail && !NativeMapInput.IsOceanOverviewVisible) || NativeMapInput.PhysicalCursor == null)
            {
                ResetEdgeHover();
                return;
            }
            NativeMapInput.Point cursor=NativeMapInput.PhysicalCursor();
            int nativeWidth = Marshal.ReadInt32(view,0x34), nativeHeight = Marshal.ReadInt32(view,0x38);
            NativeMapInput.Point edge = detail
                ? NativeMapInput.EdgeScrollPoint(cursor.X, cursor.Y, nativeWidth, nativeHeight)
                : NativeMapInput.EdgeScrollPoint(WindowedMapBridge.Layout.OverviewMap, cursor.X, cursor.Y, nativeWidth, nativeHeight);
            // The detail map's native setter invalidates even when clamped.
            // The ocean view has its own camera and handles its own limits.
            if (detail) edge = NativeMapInput.LimitVerticalEdge(edge, nativeHeight, Marshal.ReadInt32(active,0x68), height);
            int direction = NativeMapInput.EdgeDirection(edge, nativeWidth, nativeHeight);
            bool blocked = direction != 0 && WindowedMapBridge.EdgeScrollInputBlocked();
            long now = (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
            bool ready = edgeHover.IsReady(blocked ? 0 : direction, now);
            if (direction != 0 && (!ready || (detail && WindowedMapBridge.IsMapScrolling)))
                edge = new NativeMapInput.Point { X = -1000, Y = -1000 };
            Marshal.StructureToPtr(edge,point,false);
        }
        static void OnFocus(IntPtr animation) { ScopedIdle(animation, originalFocus); }
        static void OnTransparent(IntPtr animation) { ScopedIdle(animation, originalTransparent); }
        static void ScopedIdle(IntPtr animation, Idle original)
        {
            IntPtr owner = Marshal.ReadIntPtr(animation, 4);
            if (owner != active || !IsActive()) { original(animation); return; }
            WindowedMapBridge.BeginMapDraw();
            try { using (UseNativeMapBounds(owner)) original(animation); }
            finally { WindowedMapBridge.EndMapDraw(); }
        }
        static void OnFlashSelection(IntPtr map, int phase)
        {
            if (map != active || !IsActive()) { originalFlash(map, phase); return; }
            PaintSelection(map, phase, true);
            selectionFlashes++;
        }
        static void PaintSelection(IntPtr map, int phase, bool requestPresent)
        {
            WindowedMapBridge.BeginMapDraw();
            try { using (UseNativeMapBounds(map)) originalFlash(map, phase); }
            finally { WindowedMapBridge.EndMapDraw(requestPresent); }
        }
        internal static void InstallSelectionClipHook(int site, int target)
        {
            // The flash routine keeps the map in ESI and the map-local dirty
            // rectangle at ESP+0x24 before pushing the original port argument.
            byte[] stub = {
                0x8d, 0x54, 0x24, 0x2c,       // lea edx,[esp+0x2c] (return address and port pushed)
                0x52, 0x56,                   // push bounds; push map
                0xff, 0x74, 0x24, 0x0c,       // push the original port
                0xb8, 0, 0, 0, 0,             // mov eax,callback
                0xff, 0xd0,                   // call eax
                0x83, 0xc4, 0x0c, 0xc3        // discard callback args; return to native caller
            };
            Buffer.BlockCopy(BitConverter.GetBytes(Marshal.GetFunctionPointerForDelegate(selectionClipHook).ToInt32()), 0, stub, 11, 4);
            NativePatch.RedirectCall(site, target, stub);
        }
        static byte OnSelectionClip(IntPtr port, IntPtr map, IntPtr bounds)
        {
            if (map != active || !IsActive() || Marshal.ReadByte(map, SelectionPhaseOffset) != 0)
                return originalSelectionClip(port);

            // Recompose the normal phase with the current unit, terrain and
            // labels. The direct erase can restore only a resident cache slot.
            QueueMapRedraw(map, bounds);
            return 1; // The native empty-clip branch runs its normal cleanup.
        }
        static void OnAnimationInvalidate(IntPtr map, IntPtr dirty, int erase)
        {
            if (map != active || dirty == IntPtr.Zero || !IsActive()) { originalInvalidate(map, dirty, erase); return; }
            QueueMapRedraw(map, dirty);
        }
        static void QueueMapRedraw(IntPtr map, IntPtr dirty)
        {
            Rect area = (Rect)Marshal.PtrToStructure(dirty, typeof(Rect));
            if (AccumulateAnimationBounds(area, width, height, animationMap == map, ref animationDirty))
            {
                animationMap = map;
                // Present after the native Tick has finished advancing its frame.
                WindowedMapBridge.RequestPresent();
            }
        }
        internal static bool AccumulateAnimationBounds(Rect next, int mapWidth, int mapHeight, bool hasDirty, ref Rect dirty)
        {
            next.Left = Math.Max(next.Left, 0); next.Top = Math.Max(next.Top, 0);
            next.Right = Math.Min(next.Right, mapWidth); next.Bottom = Math.Min(next.Bottom, mapHeight);
            if (next.Left >= next.Right || next.Top >= next.Bottom) return false;
            if (hasDirty)
            {
                next.Left = Math.Min(next.Left, dirty.Left); next.Top = Math.Min(next.Top, dirty.Top);
                next.Right = Math.Max(next.Right, dirty.Right); next.Bottom = Math.Max(next.Bottom, dirty.Bottom);
            }
            dirty = next;
            return true;
        }
        static void DrawMapRegion(IntPtr map, IntPtr bounds)
        {
            using (UseNativeMapBounds(map)) originalDraw(map, bounds);
            selectionNeedsRedraw = true;
        }
        static void FinishMapFrame()
        {
            DrawPendingAnimation();
            if (!selectionNeedsRedraw || drawing || !IsActive()) return;
            selectionNeedsRedraw = false;
            // A regular map draw paints the neutral sprite. Restore the native
            // highlight after the last redraw and before publishing the frame.
            int phase = Marshal.ReadByte(active, SelectionPhaseOffset);
            if (phase != 0) PaintSelection(active, phase, false);
        }
        static void DrawPendingAnimation()
        {
            if (animationMap == IntPtr.Zero) return;
            IntPtr map = animationMap;
            animationMap = IntPtr.Zero;
            if (map != active || drawing || !IsActive()) return;

            Marshal.StructureToPtr(animationDirty, rectangle, false);
            drawing = true;
            WindowedMapBridge.BeginMapDraw();
            try { DrawMapRegion(map, rectangle); animationPaints++; }
            finally { drawing = false; WindowedMapBridge.EndMapDraw(false); }
        }
        static void OnMiniSize(IntPtr self, IntPtr value)
        {
            mini=self;
            if(IsActive())UpdateMini(self);else originalMini(self,value);
        }
        static void OnMiniDraw(IntPtr self,IntPtr dirty)
        {
            mini=self;
            if(IsActive()) UpdateMini(self);
            originalMiniDraw(self,dirty);
        }
        static byte OnMiniIndicator(IntPtr self)
        {
            if(!IsActive())return 0; // execute the original marker block
            Imp2Net.Graphics.PixelRect marker=Imp2Net.Graphics.MinimapViewportGeometry.Calculate(
                Marshal.ReadInt32(active,0x64),Marshal.ReadInt32(active,0x68),width,height,
                Marshal.ReadInt32(self,0x8c),Marshal.ReadInt32(self,0x90));
            foreColor(0xffffff);
            try {
                moveTo(marker.Left,marker.Top);
                lineTo(marker.Right-1,marker.Top);lineTo(marker.Right-1,marker.Bottom-1);
                lineTo(marker.Left,marker.Bottom-1);lineTo(marker.Left,marker.Top);
            }
            finally { foreColor(0);backColor(0xffffff); }
            return 1;
        }
        static void UpdateMini(IntPtr self)
        {
            int columns=(width+63)/64,rows=(height+63)/64;
            if(Marshal.ReadInt32(self,0x9c)==columns && Marshal.ReadInt32(self,0xa0)==rows)return;
            IntPtr value = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt32(value,columns);Marshal.WriteInt32(value,4,rows);
                originalMini(self, value);
            }
            finally { Marshal.FreeHGlobal(value); }
        }
    }

    // Startup runs before the game creates windows or starts any map drawing.
    // Each mutation is recorded so installation can be rolled back as one unit.
    public static class NativePatch
    {
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool VirtualProtect(IntPtr p, UIntPtr n, uint flags, out uint old);
        [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr p, UIntPtr n, uint allocation, uint flags);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool VirtualFree(IntPtr p,UIntPtr n,uint kind);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr process, IntPtr p, UIntPtr n);
        static readonly Dictionary<int, byte[]> originals = new Dictionary<int, byte[]>();
        static readonly List<IntPtr> trampolines=new List<IntPtr>();
        public static void Require(int address, byte[] expected)
        {
            byte[] actual = new byte[expected.Length]; Marshal.Copy((IntPtr)address, actual, 0, actual.Length);
            for (int i=0;i<actual.Length;i++) if (actual[i]!=expected[i])
                throw new InvalidOperationException("Native signature mismatch at 0x" + address.ToString("X8"));
        }
        public static void RequireCall(int address, int target)
        { Require(address, Branch(0xe8,address,target)); }
        public static byte[] Branch(byte opcode, int from, int to)
        { byte[] b=new byte[5]; b[0]=opcode; Buffer.BlockCopy(BitConverter.GetBytes(unchecked(to-from-5)),0,b,1,4); return b; }
        public static void Write(int address, byte[] value)
        {
            if (!originals.ContainsKey(address)) { byte[] oldBytes=new byte[value.Length]; Marshal.Copy((IntPtr)address,oldBytes,0,oldBytes.Length); originals.Add(address,oldBytes); }
            uint old;
            if (!VirtualProtect((IntPtr)address,(UIntPtr)value.Length,0x40,out old)) throw new System.ComponentModel.Win32Exception();
            try { Marshal.Copy(value,0,(IntPtr)address,value.Length); }
            finally { uint ignored; if(!VirtualProtect((IntPtr)address,(UIntPtr)value.Length,old,out ignored)) throw new System.ComponentModel.Win32Exception(); }
            if (!FlushInstructionCache(GetCurrentProcess(),(IntPtr)address,(UIntPtr)value.Length)) throw new System.ComponentModel.Win32Exception();
        }
        public static void Pointer(int address, Delegate callback)
        { Write(address,BitConverter.GetBytes(Marshal.GetFunctionPointerForDelegate(callback).ToInt32())); }
        internal static void RedirectCall(int address, int originalTarget, byte[] stub)
        {
            RequireCall(address, originalTarget);
            IntPtr code = VirtualAlloc(IntPtr.Zero, (UIntPtr)stub.Length, 0x3000, 0x04);
            if (code == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            trampolines.Add(code);
            Marshal.Copy(stub, 0, code, stub.Length);
            uint old;
            if (!VirtualProtect(code, (UIntPtr)stub.Length, 0x20, out old) ||
                !FlushInstructionCache(GetCurrentProcess(), code, (UIntPtr)stub.Length))
                throw new System.ComponentModel.Win32Exception();
            Write(address, Branch(0xe8, address, code.ToInt32()));
        }
        public static IntPtr Trampoline(int address, byte[] displaced, Delegate callback)
        {
            Require(address,displaced);
            IntPtr code=VirtualAlloc(IntPtr.Zero,(UIntPtr)(displaced.Length+5),0x3000,0x04);
            if (code==IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            trampolines.Add(code);
            Marshal.Copy(displaced,0,code,displaced.Length);
            byte[] tail=Branch(0xe9,code.ToInt32()+displaced.Length,address+displaced.Length);
            Marshal.Copy(tail,0,IntPtr.Add(code,displaced.Length),5);
            uint old;
            if(!VirtualProtect(code,(UIntPtr)(displaced.Length+5),0x20,out old) || !FlushInstructionCache(GetCurrentProcess(),code,(UIntPtr)(displaced.Length+5)))
                throw new System.ComponentModel.Win32Exception();
            byte[] redirect=new byte[displaced.Length]; for(int i=0;i<redirect.Length;i++)redirect[i]=0x90;
            Buffer.BlockCopy(Branch(0xe9,address,Marshal.GetFunctionPointerForDelegate(callback).ToInt32()),0,redirect,0,5);
            Write(address,redirect); return code;
        }
        // ESI owns the native minimap at this block. The callback may handle it
        // and branch to a balanced native exit, or run the original non-relative
        // instructions and continue unchanged. All code allocations roll back.
        public static void ConditionalEsiBlock(int address,byte[] displaced,Delegate callback,int handledExit)
        {
            if(displaced.Length<5)throw new ArgumentException("Block must hold a branch.");
            Require(address,displaced);
            int length=17+displaced.Length+5;
            IntPtr code=VirtualAlloc(IntPtr.Zero,(UIntPtr)length,0x3000,4);
            if(code==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            trampolines.Add(code);
            byte[] stub=new byte[length];stub[0]=0x56; // push esi; cdecl callback(owner)
            Buffer.BlockCopy(Branch(0xe8,code.ToInt32()+1,Marshal.GetFunctionPointerForDelegate(callback).ToInt32()),0,stub,1,5);
            stub[6]=0x83;stub[7]=0xc4;stub[8]=4;stub[9]=0x84;stub[10]=0xc0;
            stub[11]=0x0f;stub[12]=0x85;
            Buffer.BlockCopy(BitConverter.GetBytes(unchecked(handledExit-code.ToInt32()-17)),0,stub,13,4);
            Buffer.BlockCopy(displaced,0,stub,17,displaced.Length);
            Buffer.BlockCopy(Branch(0xe9,code.ToInt32()+17+displaced.Length,address+displaced.Length),0,stub,17+displaced.Length,5);
            Marshal.Copy(stub,0,code,length);
            uint previous;
            if(!VirtualProtect(code,(UIntPtr)length,0x20,out previous) || !FlushInstructionCache(GetCurrentProcess(),code,(UIntPtr)length))
                throw new System.ComponentModel.Win32Exception();
            byte[] redirect=new byte[displaced.Length];for(int i=0;i<redirect.Length;i++)redirect[i]=0x90;
            Buffer.BlockCopy(Branch(0xe9,address,code.ToInt32()),0,redirect,0,5);Write(address,redirect);
        }
        public static void Rollback()
        {
            var copy=new List<KeyValuePair<int,byte[]>>(originals);
            copy.Reverse(); foreach(var item in copy) Write(item.Key,item.Value);
            originals.Clear();
            foreach(IntPtr p in trampolines) if(!VirtualFree(p,UIntPtr.Zero,0x8000)) throw new System.ComponentModel.Win32Exception();
            trampolines.Clear();
        }
    }
}
