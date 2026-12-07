using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Imp2Net;
class TestNativeMapProjection
{
    const BindingFlags StaticPrivate = BindingFlags.NonPublic | BindingFlags.Static;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void EdgeCall(IntPtr view,IntPtr point);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void CameraCall(IntPtr map, int column, int row, int redraw);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)] delegate void MoveAnimations(IntPtr animator, int dx, int dy, NativeMapRenderer.Rect visible);
    static int edgeVisible;
    static int EdgeVisibility(IntPtr map) { return edgeVisible; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte BlockHandler(IntPtr owner);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int BlockCall(IntPtr owner);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SelectionClipCall(IntPtr map, IntPtr port, IntPtr bounds);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SeaLine(int column1, int row1, int xOffset1, int yOffset1,
        int column2, int row2, int xOffset2, int yOffset2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void LinePoint(int x, int y);
    static byte handled;
    static IntPtr blockOwner;
    static byte HandleBlock(IntPtr owner) { blockOwner=owner;return handled; }
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr p,UIntPtr n,uint allocation,uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr p,UIntPtr n,uint kind);
    static int animationDraws, nativeInvalidations, flashPhase;
    static int flashDraws, redrawsAtFlash, clipChecks;
    static IntPtr checkedPort;
    static NativeMapRenderer.Rect renderedAnimation;
    static void RecordAnimation(IntPtr map, IntPtr area)
    {
        if (Marshal.ReadInt32(map, 0x34) != 1518 || Marshal.ReadInt32(map, 0x38) != 922 ||
            (int)typeof(WindowedMapBridge).GetField("mapDepth", StaticPrivate).GetValue(null) != 1)
            throw new Exception("Animation draw missed the HD map scope.");
        renderedAnimation = (NativeMapRenderer.Rect)Marshal.PtrToStructure(area, typeof(NativeMapRenderer.Rect));
        animationDraws++;
    }
    static void RecordNativeInvalidation(IntPtr view, IntPtr area, int erase) { nativeInvalidations += erase; }
    static void RecordFlash(IntPtr map, int phase)
    {
        int expectedWidth = edgeVisible == 0 ? 576 : 1518;
        if (Marshal.ReadInt32(map, 0x34) != expectedWidth ||
            (int)typeof(WindowedMapBridge).GetField("mapDepth", StaticPrivate).GetValue(null) != edgeVisible)
            throw new Exception("Selection flash used the wrong backing or viewport.");
        Marshal.WriteByte(map, 0x78, (byte)phase);
        redrawsAtFlash = animationDraws;
        flashDraws++;
        flashPhase = phase;
    }
    static byte CheckNativeClip(IntPtr port) { checkedPort = port; clipChecks++; return 0; }
    static void BindRendererCallback(string fieldName, string method)
    {
        FieldInfo field = typeof(NativeMapRenderer).GetField(fieldName, StaticPrivate);
        field.SetValue(null, Delegate.CreateDelegate(field.FieldType, typeof(TestNativeMapProjection).GetMethod(method, StaticPrivate)));
    }
    static int previewCopies;
    static void RecordPreviewCopy(IntPtr source, IntPtr destination, IntPtr sourceRect, IntPtr destinationRect, int mode, IntPtr mask)
    {
        previewCopies++;
    }
    static int CheckTerrainPreviewCopy(byte[] file)
    {
        int site = NativeMapRenderer.TerrainPreviewCopySite;
        CompareBytes(file, site, NativePatch.Branch(0xe8, site, NativeMapRenderer.CopyBitsTarget));
        BindRendererCallback("originalCopy", "RecordPreviewCopy");
        var copy = (Delegate)typeof(NativeMapRenderer).GetField("terrainPreviewCopyHook", StaticPrivate).GetValue(null);
        IntPtr area = Marshal.AllocHGlobal(16);
        try
        {
            int[,] cases = { { -64, 0, 0 }, { 0, -64, 0 }, { 0, 0, 1 }, { 3840, 0, 2 } };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                int left = cases[i, 0], top = cases[i, 1];
                Marshal.StructureToPtr(new NativeMapRenderer.Rect { Left = left, Top = top, Right = left + 64, Bottom = top + 64 }, area, false);
                copy.DynamicInvoke(IntPtr.Zero, IntPtr.Zero, area, IntPtr.Zero, 0, IntPtr.Zero);
                if (previewCopies != cases[i, 2])
                    throw new Exception("Terrain preview copy did not respect its source atlas origin.");
            }
            return 5;
        }
        finally { Marshal.FreeHGlobal(area); }
    }
    static int CheckMapAnimations(IntPtr map, IntPtr clipFixture)
    {
        BindRendererCallback("originalDraw", "RecordAnimation");
        BindRendererCallback("originalInvalidate", "RecordNativeInvalidation");
        BindRendererCallback("originalFlash", "RecordFlash");
        var invalidate = typeof(NativeMapRenderer).GetMethod("OnAnimationInvalidate", StaticPrivate);
        var presentAnimation = typeof(NativeMapRenderer).GetMethod("DrawPendingAnimation", StaticPrivate);
        var flash = typeof(NativeMapRenderer).GetMethod("OnFlashSelection", StaticPrivate);
        NativeMapInput.SetActiveMap(map);
        edgeVisible = 1;
        IntPtr area = Marshal.AllocHGlobal(16);
        try
        {
            object[] args = { map, area, 1 };
            // This sprite sits wholly outside the 576x512 native hit-test viewport.
            Marshal.StructureToPtr(new NativeMapRenderer.Rect { Left = 780, Top = 700, Right = 844, Bottom = 764 }, area, false);
            invalidate.Invoke(null, args);
            if (animationDraws != 0 || nativeInvalidations != 0) throw new Exception("Visible map tick should defer the HD repaint.");
            Marshal.StructureToPtr(new NativeMapRenderer.Rect { Left = 1470, Top = 868, Right = 1534, Bottom = 932 }, area, false);
            invalidate.Invoke(null, args);
            Marshal.StructureToPtr(new NativeMapRenderer.Rect { Left = -64, Top = 80, Right = -1, Bottom = 144 }, area, false);
            invalidate.Invoke(null, args);
            presentAnimation.Invoke(null, null);
            presentAnimation.Invoke(null, null);
            if (animationDraws != 1 || renderedAnimation.Left != 780 || renderedAnimation.Top != 700 ||
                renderedAnimation.Right != 1518 || renderedAnimation.Bottom != 922)
                throw new Exception("Animation damages did not coalesce and clip at the HD map edge.");
            if (Marshal.ReadInt32(map, 0x34) != 576 || Marshal.ReadInt32(map, 0x38) != 512)
                throw new Exception("Animation left expanded bounds behind.");
            flash.Invoke(null, new object[] { map, 1 });
            if (flashPhase != 1) throw new Exception("Blink phase did not reach the native callback.");
            flash.Invoke(null, new object[] { map, 0 });
            if (flashPhase != 0) throw new Exception("Blink phase did not switch back.");
            int selectionChecks = CheckSelectionRedraw(map, area, clipFixture, flash);
            edgeVisible = 0;
            invalidate.Invoke(null, args);
            flash.Invoke(null, new object[] { map, 1 });
            if (nativeInvalidations != 1 || flashPhase != 1) throw new Exception("Hidden views lost their native animation callbacks.");
            return 7 + selectionChecks;
        }
        finally { NativeMapInput.Clear(); Marshal.FreeHGlobal(area); }
    }
    static int CheckSelectionRedraw(IntPtr map, IntPtr area, IntPtr code, MethodInfo flash)
    {
        BindRendererCallback("originalSelectionClip", "CheckNativeClip");
        var finishFrame = typeof(NativeMapRenderer).GetMethod("FinishMapFrame", StaticPrivate);
        // Match the flash routine's native call: ESI holds the map, ESP+0x24
        // holds the local rectangle, and the C caller pushes the port.
        byte[] caller = {
            0x56, 0x83, 0xec, 0x34, 0x8b, 0x74, 0x24, 0x3c, 0x8b, 0x44, 0x24, 0x44,
            0x8b, 0x10, 0x89, 0x54, 0x24, 0x24, 0x8b, 0x50, 4, 0x89, 0x54, 0x24, 0x28,
            0x8b, 0x50, 8, 0x89, 0x54, 0x24, 0x2c, 0x8b, 0x50, 0x0c, 0x89, 0x54, 0x24, 0x30,
            0xff, 0x74, 0x24, 0x40, 0, 0, 0, 0, 0,
            0x83, 0xc4, 4, 0x0f, 0xb6, 0xc0, 0x83, 0xc4, 0x34, 0x5e, 0xc3
        };
        const int callOffset = 43, targetOffset = 64;
        int site = code.ToInt32() + callOffset, target = code.ToInt32() + targetOffset;
        Array.Copy(NativePatch.Branch(0xe8, site, target), 0, caller, callOffset, 5);
        Marshal.Copy(caller, 0, code, caller.Length);
        Marshal.Copy(new byte[] { 0x31, 0xc0, 0xc3 }, 0, IntPtr.Add(code, targetOffset), 3);
        NativeMapRenderer.InstallSelectionClipHook(site, target);
        try
        {
            var clip = (SelectionClipCall)Marshal.GetDelegateForFunctionPointer(code, typeof(SelectionClipCall));
            var port = new IntPtr(0x1234);
            Marshal.StructureToPtr(new NativeMapRenderer.Rect { Left = 800, Top = 640, Right = 864, Bottom = 704 }, area, false);
            int draws = animationDraws;
            if (clip(map, port, area) != 1 || clipChecks != 0 || animationDraws != draws)
                throw new Exception("The normal blink phase still depends on the native terrain cache.");

            // A new selection can receive its highlight before the previous
            // selection's queued redraw is presented. The highlight must win.
            flash.Invoke(null, new object[] { map, 1 });
            if (clip(map, port, area) != 0 || clipChecks != 1 || checkedPort != port)
                throw new Exception("Highlight bypassed the native clip predicate or altered its port argument.");
            int flashes = flashDraws;
            finishFrame.Invoke(null, null);
            if (animationDraws != draws + 1 || renderedAnimation.Left != 800 || renderedAnimation.Top != 640 ||
                renderedAnimation.Right != 864 || renderedAnimation.Bottom != 704 ||
                flashDraws != flashes + 1 || redrawsAtFlash != animationDraws || flashPhase != 1)
                throw new Exception("A queued redraw overwrote the new unit's highlight.");
            finishFrame.Invoke(null, null);
            if (flashDraws != flashes + 1) throw new Exception("Highlight was repainted without map damage.");

            flash.Invoke(null, new object[] { map, 0 });
            flashes = flashDraws;
            if (clip(map, port, area) != 1) throw new Exception("The next normal phase did not queue a redraw.");
            finishFrame.Invoke(null, null);
            if (animationDraws != draws + 2 || flashDraws != flashes)
                throw new Exception("A stale highlight was painted over the normal phase.");

            edgeVisible = 0;
            if (clip(map, port, area) != 0 || clipChecks != 2)
                throw new Exception("Hidden map selection did not use its native clip predicate.");
            edgeVisible = 1;
            return 7;
        }
        finally { NativePatch.Rollback(); }
    }
    static int CheckNativeZoomVisibility(IntPtr map)
    {
        NativeMapInput.SetActiveMap(map);
        edgeVisible = 1;
        Action<int, int> move = delegate(int x, int y) {
            Marshal.WriteInt32(map, 0x24, x);
            Marshal.WriteInt32(map, 0x28, y);
        };
        try
        {
            move(10, 58);
            if (!NativeMapRenderer.IsActive()) throw new Exception("A visible detail map did not get HD presentation.");
            move(-1000, -1000);
            if (NativeMapRenderer.IsActive()) throw new Exception("The detail pane covers the overview after native Zoom Out.");
            typeof(NativeMapRenderer).GetMethod("OnDraw", StaticPrivate).Invoke(null, new object[] { map, IntPtr.Zero });
            move(10, 58);
            if (!NativeMapRenderer.IsActive()) throw new Exception("Native Zoom In did not return to the HD detail pane.");
            return 4;
        }
        finally { NativeMapInput.Clear(); }
    }
    static int NativeOffset(byte[] file, int address, int size)
    {
        int pe = BitConverter.ToInt32(file, 0x3c), sections = BitConverter.ToUInt16(file, pe + 6);
        int rva = address - 0x400000, section = pe + 24 + BitConverter.ToUInt16(file, pe + 20);
        for (int i = 0; i < sections; i++, section += 40)
        {
            int first = BitConverter.ToInt32(file, section + 12), length = BitConverter.ToInt32(file, section + 16);
            if (rva >= first && rva + size <= first + length)
                return BitConverter.ToInt32(file, section + 20) + rva - first;
        }
        throw new Exception("Native routine has no executable section.");
    }
    static int CompareBytes(byte[] file, int address, byte[] expected)
    {
        int offset = NativeOffset(file, address, expected.Length);
        for (int j = 0; j < expected.Length; j++)
            if (file[offset + j] != expected[j]) throw new Exception("Unexpected native bytes at 0x" + address.ToString("X8"));
        return 1;
    }
    static int CheckSeaZoneLines(byte[] file, IntPtr routine)
    {
        const int length = 0xbf, moveCall = 0x8d, lineCall = 0xb4;
        int native = NativeMapRenderer.SeaZoneLineAddress;
        CompareBytes(file, native + moveCall, NativePatch.Branch(0xe8, native + moveCall, 0x408e13));
        CompareBytes(file, native + lineCall, NativePatch.Branch(0xe8, native + lineCall, 0x403323));
        CompareBytes(file, 0x55d663, NativePatch.Branch(0xe8, 0x55d663, 0x401eab));
        Marshal.Copy(file, NativeOffset(file, native, length), routine, length);

        int draws = 0, startX = 0, startY = 0, endX = 0, endY = 0;
        LinePoint move = delegate(int x, int y) { startX = x; startY = y; };
        LinePoint line = delegate(int x, int y) { draws++; endX = x; endY = y; };
        foreach (var redirect in new[] { new KeyValuePair<int, LinePoint>(moveCall, move), new KeyValuePair<int, LinePoint>(lineCall, line) })
        {
            IntPtr target = IntPtr.Add(routine, redirect.Key);
            byte[] call = NativePatch.Branch(0xe8, target.ToInt32(), Marshal.GetFunctionPointerForDelegate(redirect.Value).ToInt32());
            Marshal.Copy(call, 0, target, call.Length);
        }
        var paint = (SeaLine)Marshal.GetDelegateForFunctionPointer(routine, typeof(SeaLine));
        try
        {
            paint(22, 10, 0, 0, 35, 15, 0, 0);
            if (draws != 0) throw new Exception("Original cull failed to reproduce the missing sea-zone border.");
            NativeMapRenderer.ResizeSeaZoneLines(routine.ToInt32(), 1629, 1364);
            paint(22, 10, -8, 0, 35, 15, 8, 0);
            if (draws != 1 || startX != 760 || startY != 704 || endX != 1192 || endY != 1024)
                throw new Exception("The original sea line did not render at HD coordinates.");
            paint(49, 20, 0, 0, 55, 25, 0, 0);
            if (draws != 2) throw new Exception("An edge-crossing sea line disappeared.");
            paint(53, 12, 0, 0, 58, 15, 0, 0);
            paint(20, 23, 0, 0, 28, 25, 0, 0);
            paint(-5, 6, 0, 0, -1, 7, 0, 0);
            if (draws != 2) throw new Exception("The expanded viewport lost its offscreen cull.");
            paint(215, 5, 0, 0, 1, 6, 0, 0);
            if (draws != 3 || startX != 32 || endX != 96) throw new Exception("A sea line crossing the world seam took the long way around.");
            NativeMapRenderer.ResizeSeaZoneLines(routine.ToInt32(), 3060, 1783);
            paint(70, 23, 0, 0, 95, 27, 0, 0);
            if (draws != 4) throw new Exception("A sea border near the far edge of 4K disappeared.");
            NativeMapRenderer.ResizeSeaZoneLines(routine.ToInt32(), 576, 512);
            paint(22, 10, 0, 0, 35, 15, 0, 0);
            paint(16, 7, 0, 0, 18, 8, 0, 0);
            if (draws != 5) throw new Exception("Restoring original size did not restore the native sea-line bounds.");
            return 10;
        }
        finally { NativePatch.Rollback(); GC.KeepAlive(move); GC.KeepAlive(line); }
    }
    static int CheckCapitalCamera()
    {
        // Native horizontal bounds [19,24] invert when 16 columns are visible.
        // Requests still move one step inside the resized range [17,19].
        int[,] cases = {
            // requested, native leading/trailing, viewport pixels, native tiles, period, expected
            { 20, 19, 24, 576, 9, 108, 20 },
            { 25, 19, 24, 576, 9, 108, 24 },
            { 18, 19, 24, 1024, 9, 108, 18 },
            { 17, 19, 24, 1024, 9, 108, 17 },
            { 19, 19, 24, 1024, 9, 108, 19 },
            { 16, 19, 24, 1025, 9, 108, 16 },
            { 10, 19, 24, 1523, 9, 108, 10 },
            { 20, 19, 24, 576, 9, 108, 20 },
            { 23, 22, 30, 922, 8, 0, 23 },
            { 24, 22, 30, 922, 8, 0, 23 },
            { 106, -1, 3, 1024, 9, 108, -2 },
            { 108, -1, 8, 1024, 9, 108, 0 },
            { 106, -1, 8, 1024, 9, 0, 1 }
        };
        for (int i = 0; i < cases.GetLength(0); i++)
        {
            int actual = NativeMapRenderer.ClampCapitalCameraAxis(cases[i, 0], cases[i, 1], cases[i, 2],
                cases[i, 3], cases[i, 4], cases[i, 5]);
            if (actual != cases[i, 6]) throw new Exception("Capital selection camera limit mismatch at case " + i);
        }
        return cases.GetLength(0);
    }
    static void RecordCapitalCamera(IntPtr map, short column, short row, int redraw)
    {
        Marshal.WriteInt32(map, 0x64, column);
        Marshal.WriteInt32(map, 0x68, row);
        Marshal.WriteInt32(map, 0x6c, redraw);
    }
    static void CheckCapitalCameraCall(IntPtr code, IntPtr map)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var native = typeof(NativeMapRenderer).GetField("originalCapitalCamera", flags);
        native.SetValue(null, Delegate.CreateDelegate(native.FieldType,
            typeof(TestNativeMapProjection).GetMethod("RecordCapitalCamera", flags)));
        var hook = (Delegate)typeof(NativeMapRenderer).GetField("capitalCameraHook", flags).GetValue(null);
        // One native thiscall with a signed short per dword and a redraw flag.
        byte[] call = { 0x8b,0x4c,0x24,4,0xff,0x74,0x24,16,0xff,0x74,0x24,16,0xff,0x74,0x24,16,0,0,0,0,0,0xc3 };
        Array.Copy(NativePatch.Branch(0xe8, IntPtr.Add(code, 16).ToInt32(), Marshal.GetFunctionPointerForDelegate(hook).ToInt32()), 0, call, 16, 5);
        Marshal.Copy(call, 0, code, call.Length);
        // Territory bounds are still the native sentinels before the scan.
        Marshal.WriteInt32(map, 0x40c, 1000); Marshal.WriteInt32(map, 0x410, -1000);
        Marshal.WriteInt32(map, 0x414, 1000); Marshal.WriteInt32(map, 0x418, -1000);
        var invoke = (CameraCall)Marshal.GetDelegateForFunctionPointer(code, typeof(CameraCall));
        invoke(map, -2, 35, 1);
        if (Marshal.ReadInt32(map, 0x64) != -2 || Marshal.ReadInt32(map, 0x68) != 35 || Marshal.ReadInt32(map, 0x6c) != 1)
            throw new Exception("Capital camera callback ABI or native fallback changed");
    }
    static int CheckResizeCameraKeepsAnimationAligned(byte[] file, IntPtr routine, IntPtr map)
    {
        const int cameraAddress = 0x55aa30, length = 0x115;
        const int tileCall = 0x90, animatorCall = 0x106;
        CompareBytes(file, cameraAddress + tileCall, NativePatch.Branch(0xe8, cameraAddress + tileCall, 0x401a00));
        CompareBytes(file, cameraAddress + animatorCall, NativePatch.Branch(0xe8, cameraAddress + animatorCall, 0x40104b));
        CompareBytes(file, 0x40104b, NativePatch.Branch(0xe9, 0x40104b, 0x4b9ec0));
        Marshal.Copy(file, NativeOffset(file, cameraAddress, length), routine, length);

        IntPtr cells = Marshal.AllocHGlobal(12), world = Marshal.AllocHGlobal(0x7e05), vtable = Marshal.AllocHGlobal(0x21c);
        FieldInfo camera = typeof(NativeMapRenderer).GetField("baseCamera", StaticPrivate);
        FieldInfo viewportHeight = typeof(NativeMapRenderer).GetField("height", StaticPrivate);
        object previousHeight = viewportHeight.GetValue(null), previousCamera = camera.GetValue(null);
        IntPtr previousVtable = Marshal.ReadIntPtr(map);
        int moves = 0, spriteX = 300, spriteY = 300;
        NativeMapRenderer.Rect retained = new NativeMapRenderer.Rect();
        MoveAnimations move = delegate(IntPtr animator, int dx, int dy, NativeMapRenderer.Rect visible)
        {
            if (animator != cells) throw new Exception("Camera change reached the wrong animator.");
            spriteX += dx;
            spriteY += dy;
            retained = visible;
            moves++;
        };
        try
        {
            // Use the shipped camera code with fixture globals and leaf calls.
            Marshal.WriteIntPtr(cells, world);
            Marshal.WriteInt32(cells, 4, 3060 / 64);
            Marshal.WriteIntPtr(cells, 8, cells);
            Marshal.WriteByte(world, 0x7e04, 0);
            Marshal.WriteIntPtr(routine, 0x01, cells);
            Marshal.WriteIntPtr(routine, 0x1c, IntPtr.Add(cells, 4));
            Marshal.WriteIntPtr(routine, 0x97, cells);
            Marshal.WriteIntPtr(routine, 0xfc, IntPtr.Add(cells, 8));
            Marshal.WriteIntPtr(map, 0x20, IntPtr.Zero); // The fixture has no UI parent to invalidate.
            IntPtr tile = IntPtr.Add(routine, 0x120);
            byte[] returnZero = { 0x31, 0xc0, 0xc3 };
            Marshal.Copy(returnZero, 0, tile, returnZero.Length);
            foreach (var redirect in new[] { new KeyValuePair<int, IntPtr>(tileCall, tile),
                new KeyValuePair<int, IntPtr>(animatorCall, Marshal.GetFunctionPointerForDelegate(move)) })
            {
                IntPtr call = IntPtr.Add(routine, redirect.Key);
                byte[] branch = NativePatch.Branch(0xe8, call.ToInt32(), redirect.Value.ToInt32());
                Marshal.Copy(branch, 0, call, branch.Length);
            }
            camera.SetValue(null, Marshal.GetDelegateForFunctionPointer(routine, camera.FieldType));
            Action<int, int> resize = delegate(int height, int lastRow)
            {
                // Mirror the patched comparison and retention extents for this layout.
                viewportHeight.SetValue(null, height);
                Marshal.WriteByte(routine, 0x6e, (byte)lastRow);
                Marshal.WriteInt32(routine, 0x72, lastRow);
                Marshal.WriteInt32(routine, 0xea, 3060 + 64);
                Marshal.WriteInt32(routine, 0xef, height + 64);
                NativeMapRenderer.ClampResizedCamera(map);
            };

            Marshal.WriteInt32(map, 0x64, 30 * 64);
            Marshal.WriteInt32(map, 0x68, 39 * 64);
            resize(1783, 32); // The recorded jump from a dragged window to maximized.
            if (moves != 1 || Marshal.ReadInt32(map, 0x68) != 32 * 64 || spriteY != 300 + 7 * 64 ||
                retained.Left != -64 || retained.Top != -64 || retained.Right != 3124 || retained.Bottom != 1847)
                throw new Exception("Maximize moved the terrain without rebasing animation positions and bounds.");
            resize(1303, 39);
            if (moves != 1 || Marshal.ReadInt32(map, 0x68) != 32 * 64) throw new Exception("Restoring the window moved a camera already inside its bounds.");

            Marshal.WriteInt32(map, 0x68, 39 * 64);
            spriteY = 300;
            resize(1500, 36);
            resize(1783, 32);
            if (moves != 3 || spriteX != 300 || spriteY != 300 + 7 * 64)
                throw new Exception("Dragging and maximizing disagree on the final animation position.");

            // Exercise wheel recentering through the real native virtual setter.
            const int zoomWidth = 507, zoomHeight = 399, zoomLastRow = (3840 - zoomHeight) / 64;
            Marshal.WriteInt32(cells, 4, zoomWidth / 64);
            Marshal.WriteByte(routine, 0x6e, zoomLastRow);
            Marshal.WriteInt32(routine, 0x72, zoomLastRow);
            Marshal.WriteInt32(routine, 0xea, zoomWidth + 64);
            Marshal.WriteInt32(routine, 0xef, zoomHeight + 64);
            Marshal.WriteIntPtr(vtable, 0x218, routine);
            Marshal.WriteIntPtr(map, vtable);
            Marshal.WriteInt32(map, 0x68, 36 * 64);
            spriteX = spriteY = 300;
            NativeMapRenderer.MoveCameraForZoom(map, 101, 70);
            if (moves != 4 || Marshal.ReadInt32(map, 0x64) != 32 * 64 || Marshal.ReadInt32(map, 0x68) != 37 * 64 ||
                spriteX != 172 || spriteY != 236 || retained.Right != zoomWidth + 64 || retained.Bottom != zoomHeight + 64)
                throw new Exception(String.Format("Wheel zoom expected four moves, camera (2048,2368), sprite (172,236), and retention (571,463). Got {0}, ({1},{2}), ({3},{4}), ({5},{6}).",
                    moves, Marshal.ReadInt32(map, 0x64), Marshal.ReadInt32(map, 0x68), spriteX, spriteY, retained.Right, retained.Bottom));

            Marshal.WriteInt32(map, 0x64, 107 * 64);
            Marshal.WriteInt32(map, 0x68, zoomLastRow * 64);
            NativeMapRenderer.MoveCameraForZoom(map, 65, 128);
            if (moves != 5 || Marshal.ReadInt32(map, 0x64) != 0 || Marshal.ReadInt32(map, 0x68) != zoomLastRow * 64)
                throw new Exception("Wheel zoom bypassed native world wrapping or the southern camera limit.");
            return 8;
        }
        finally
        {
            camera.SetValue(null, previousCamera);
            viewportHeight.SetValue(null, previousHeight);
            Marshal.WriteIntPtr(map, previousVtable);
            Marshal.FreeHGlobal(world);
            Marshal.FreeHGlobal(cells);
            Marshal.FreeHGlobal(vtable);
            GC.KeepAlive(move);
        }
    }
    static int Main(string[] args)
    {
        byte[] file=File.ReadAllBytes(args[0]);
        int pe=BitConverter.ToInt32(file,0x3c),sections=BitConverter.ToUInt16(file,pe+6),s=pe+24+BitConverter.ToUInt16(file,pe+20),offset=-1;
        for(int i=0;i<sections;i++,s+=40)
        {
            int rva=BitConverter.ToInt32(file,s+12),length=BitConverter.ToInt32(file,s+16);
            if(0x14f680>=rva && 0x14f680<rva+length) offset=BitConverter.ToInt32(file,s+20)+0x14f680-rva;
        }
        if(offset<0 || file[offset]!=0x0f || file[offset+0x8c]!=0xc3) throw new Exception("Unsupported native projection.");
        IntPtr code=VirtualAlloc(IntPtr.Zero,(UIntPtr)4096,0x3000,0x40),map=Marshal.AllocHGlobal(0x41c),xy=Marshal.AllocHGlobal(4);
        try
        {
            Marshal.Copy(file,offset,code,0x8d);
            FieldInfo field=typeof(NativeMapRenderer).GetField("project",BindingFlags.NonPublic|BindingFlags.Static);
            field.SetValue(null,Marshal.GetDelegateForFunctionPointer(code,field.FieldType));
            int checks=CheckCapitalCamera();
            checks += CheckTerrainPreviewCopy(file);
            CheckCapitalCameraCall(IntPtr.Add(code, 768),map);checks++;
            Marshal.WriteInt32(map,0x34,576);Marshal.WriteInt32(map,0x38,512);
            typeof(NativeMapRenderer).GetField("width",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,1518);
            typeof(NativeMapRenderer).GetField("height",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,922);
            using(NativeMapRenderer.UseNativeMapBounds(map)) {
                if(Marshal.ReadInt32(map,0x34)!=1518 || Marshal.ReadInt32(map,0x38)!=922)throw new Exception("Map draw extent missing");checks++;
                using(NativeMapRenderer.UseNativeMapBounds(map)) { }
                if(Marshal.ReadInt32(map,0x34)!=1518)throw new Exception("Nested map bounds lost");checks++;
            }
            if(Marshal.ReadInt32(map,0x34)!=576 || Marshal.ReadInt32(map,0x38)!=512)throw new Exception("Map steals logical sidebar hit area after drawing");checks++;
            try { using(NativeMapRenderer.UseNativeMapBounds(map)) throw new InvalidOperationException("fixture"); } catch(InvalidOperationException) { }
            if(Marshal.ReadInt32(map,0x34)!=576 || Marshal.ReadInt32(map,0x38)!=512)throw new Exception("Exceptional draw leaves enlarged map hit area");checks++;
            foreach(int cameraX in new int[]{0,4160,6848})
            foreach(int cameraY in new int[]{0,1344,3328})
            foreach(int row in new int[]{0,1,25,59})
            {
                int column=69;Marshal.WriteInt32(map,0x64,cameraX);Marshal.WriteInt32(map,0x68,cameraY);
                NativeMapRenderer.ProjectForTerrain(map,row*108+column,xy);
                int x=column*64+(row%2)*32-cameraX;while(x< -64)x+=6912;
                if(Marshal.ReadInt16(xy)!=x || Marshal.ReadInt16(xy,2)!=row*64-cameraY) throw new Exception("Native projection output ordering/ABI mismatch.");
                checks++;
            }
            IntPtr view=Marshal.AllocHGlobal(96),vtable=Marshal.AllocHGlobal(0x150),point=Marshal.AllocHGlobal(8);
            try {
                // Execute the real managed edge callback through the native
                // ThisCall call-site shape, including callee stack cleanup.
                byte[] convert={0x8b,0x44,0x24,4,0xff,0x00,0xff,0x40,4,0xc2,4,0};
                Marshal.Copy(convert,0,IntPtr.Add(code,256),convert.Length);
                Marshal.WriteIntPtr(view,vtable);Marshal.WriteIntPtr(vtable,0x148,IntPtr.Add(code,256));
                Marshal.WriteInt32(view,0x34,800);Marshal.WriteInt32(view,0x38,600);
                Delegate hook=(Delegate)typeof(NativeMapRenderer).GetField("edgePointHook",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
                byte[] wrapper={0x8b,0x4c,0x24,4,0xff,0x74,0x24,8,0,0,0,0,0,0x90,0xc3};
                Array.Copy(NativePatch.Branch(0xe8,IntPtr.Add(code,520).ToInt32(),Marshal.GetFunctionPointerForDelegate(hook).ToInt32()),0,wrapper,8,5);
                Marshal.Copy(wrapper,0,IntPtr.Add(code,512),wrapper.Length);
                EdgeCall call=(EdgeCall)Marshal.GetDelegateForFunctionPointer(IntPtr.Add(code,512),typeof(EdgeCall));
                FieldInfo shown=typeof(NativeMapInput).GetField("isShown",BindingFlags.NonPublic|BindingFlags.Static);
                shown.SetValue(null,Delegate.CreateDelegate(shown.FieldType,typeof(TestNativeMapProjection).GetMethod("EdgeVisibility",BindingFlags.NonPublic|BindingFlags.Static)));
                typeof(NativeMapInput).GetField("installed",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,true);
                typeof(NativeMapRenderer).GetField("active",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,map);
                Marshal.WriteInt32(map,0x703900);NativeMapInput.SetActiveMap(map);NativeMapInput.SetMapBounds(18,104,1518,922);
                Marshal.WriteInt32(map,0x24,10);Marshal.WriteInt32(map,0x28,58);
                int[,] cases={{1535,104,1,-1000,-1000},{777,565,1,400,300},{1536,565,1,-1000,-1000},{1535,104,0,78,89}};
                for(int i=0;i<cases.GetLength(0);i++) {
                    int px=cases[i,0],py=cases[i,1];edgeVisible=cases[i,2];
                    NativeMapInput.PhysicalCursor=delegate { return new NativeMapInput.Point {X=px,Y=py}; };
                    Marshal.WriteInt32(point,77);Marshal.WriteInt32(point,4,88);call(view,point);
                    if(Marshal.ReadInt32(point)!=cases[i,3] || Marshal.ReadInt32(point,4)!=cases[i,4])throw new Exception("Native edge callback ABI/visibility mismatch");checks++;
                }
                NativeMapInput.Clear();edgeVisible=1;Marshal.WriteInt32(point,77);Marshal.WriteInt32(point,4,88);call(view,point);
                if(Marshal.ReadInt32(point)!=78 || Marshal.ReadInt32(point,4)!=89)throw new Exception("Inactive edge callback changed native conversion");checks++;
                checks += CheckMapAnimations(map, IntPtr.Add(code, 3072));
                checks += CheckNativeZoomVisibility(map);
            }
            finally { Marshal.FreeHGlobal(view);Marshal.FreeHGlobal(vtable);Marshal.FreeHGlobal(point); }
            byte[] block={0x56,0x8b,0x74,0x24,8,0xb8,42,0,0,0,0x90,0x90,0x90,0x90,0x90,0x90,0x90,0x90,0x90,0x5e,0xc3};
            Marshal.Copy(block,0,IntPtr.Add(code,1024),block.Length);
            byte[] exit={0xb8,99,0,0,0,0x5e,0xc3};Marshal.Copy(exit,0,IntPtr.Add(code,1100),exit.Length);
            byte[] displaced=new byte[14];Array.Copy(block,5,displaced,0,14);
            BlockHandler handler=HandleBlock;
            NativePatch.ConditionalEsiBlock(IntPtr.Add(code,1029).ToInt32(),displaced,handler,IntPtr.Add(code,1100).ToInt32());
            try {
                BlockCall call=(BlockCall)Marshal.GetDelegateForFunctionPointer(IntPtr.Add(code,1024),typeof(BlockCall));
                for(int i=0;i<100;i++) {
                    handled=(byte)(i%2);int result=call(new IntPtr(0x1234));
                    if(result!=(handled==0?42:99) || blockOwner!=new IntPtr(0x1234))throw new Exception("Conditional native marker block ABI/stack mismatch");checks++;
                }
            }
            finally { NativePatch.Rollback();GC.KeepAlive(handler); }
            checks += CompareBytes(file, NativeMapRenderer.FlashSelectionAddress, NativeMapRenderer.FlashSelectionSignature);
            foreach (int slot in NativeMapRenderer.ScrollMapSlots)
                checks += CompareBytes(file, slot, BitConverter.GetBytes(NativeMapRenderer.ScrollMapTarget));
            checks += CompareBytes(file, NativeMapRenderer.SelectionClipSite, NativePatch.Branch(0xe8, NativeMapRenderer.SelectionClipSite, NativeMapRenderer.SelectionClipTarget));
            checks += CompareBytes(file, NativeMapRenderer.SelectionClipSite + 5, NativeMapRenderer.SelectionClipContinuation);
            foreach (int site in NativeMapRenderer.AnimationInvalidateSites)
                checks += CompareBytes(file, site, NativePatch.Branch(0xe8, site, NativeMapRenderer.AnimationInvalidateTarget));
            foreach (int site in NativeMapRenderer.TownLabelStyleSites)
                checks += CompareBytes(file, site, NativePatch.Branch(0xe8, site, NativeMapRenderer.TownLabelStyleTarget));
            checks += CompareBytes(file, NativeMapRenderer.SeaLabelStyleSite, NativePatch.Branch(0xe8, NativeMapRenderer.SeaLabelStyleSite, NativeMapRenderer.SeaLabelStyleTarget));
            checks += CompareBytes(file, NativeMapRenderer.SeaLabelColorSite, NativePatch.Branch(0xe8, NativeMapRenderer.SeaLabelColorSite, NativeMapRenderer.SeaLabelColorTarget));
            if (WindowedMapBridge.ResolveMapTextScale(800, 0) != 1 ||
                WindowedMapBridge.ResolveMapTextScale(1360, 0) != 1.125 ||
                WindowedMapBridge.ResolveMapTextScale(1920, 0) != 1.25 ||
                WindowedMapBridge.ResolveMapTextScale(3840, 0) != 1.25 ||
                WindowedMapBridge.ResolveMapTextScale(3840, 1) != 1 ||
                WindowedMapBridge.ResolveMapTextScale(1280, 2) != 1.5 ||
                NativeMapRenderer.ScaleMapLabelSize(14, 1.25) != 18 ||
                NativeMapRenderer.ScaleMapLabelSize(18, 1.25) != 23 ||
                NativeMapRenderer.ScaleMapLabelSize(0, 1.25) != 0)
                throw new Exception("Map label sizing no longer follows the automatic and configured scales.");
            checks += 9;
            checks += CheckSeaZoneLines(file, IntPtr.Add(code, 1536));
            checks += CheckResizeCameraKeepsAnimationAligned(file, IntPtr.Add(code, 2048), map);
            byte[] parkedCoordinate = BitConverter.GetBytes(NativeMapInput.ParkedMapCoordinate);
            checks += CompareBytes(file, 0x60ab70, new byte[] { 0xb8, parkedCoordinate[0], parkedCoordinate[1], parkedCoordinate[2], parkedCoordinate[3],
                0xa3, 0xf8, 0x08, 0x76, 0x00, 0xa3, 0xfc, 0x08, 0x76, 0x00, 0xc3 });
            Console.WriteLine("PASS: {0} native projection, resize and wheel camera alignment, edge, sea borders, map labels, zoom visibility, animation dispatch and minimap block ABI checks.",checks);return 0;
        }
        finally { Marshal.FreeHGlobal(xy);Marshal.FreeHGlobal(map);if(code!=IntPtr.Zero)VirtualFree(code,UIntPtr.Zero,0x8000); }
    }
}
