using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Imp2Net;
using Imp2Net.Graphics;
class VerifyWindowBridge
{
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);
    [DllImport("gdi32.dll")] static extern uint SetPixel(IntPtr dc, int x, int y, uint color);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,IntPtr info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dc, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint operation);
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int width, int height, uint operation);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr dc, uint color);
    [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("user32.dll", ExactSpelling = true)] static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wp, IntPtr lp);
    [DllImport("gdi32.dll", ExactSpelling = true)] static extern int GetObjectA(IntPtr handle, int size, IntPtr value);
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out WindowedMapBridge.Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref WindowedMapBridge.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", CharSet=CharSet.Ansi)] static extern IntPtr SendMessageA(IntPtr window, uint message, IntPtr wp, string text);
    [DllImport("user32.dll", CharSet=CharSet.Ansi)] static extern int GetWindowTextA(IntPtr window, StringBuilder text, int capacity);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateEnhMetaFileW(IntPtr reference,string filename,IntPtr bounds,string description);
    [DllImport("gdi32.dll")] static extern IntPtr CloseEnhMetaFile(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr metafile);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MetaRecord(IntPtr dc,IntPtr handles,IntPtr record,int count,IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr MouseProcedure(IntPtr window,uint message,IntPtr wp,IntPtr lp);
    [DllImport("gdi32.dll")] static extern bool EnumEnhMetaFile(IntPtr dc,IntPtr metafile,MetaRecord callback,IntPtr data,IntPtr bounds);
    static int checks;
    static void Eq(int actual,int expected,string label) { if(actual!=expected) throw new Exception(label+": "+actual+" != "+expected); checks++; }
    static void Set(string name,object value) { typeof(WindowedMapBridge).GetProperty(name).GetSetMethod(true).Invoke(null,new object[]{value}); }
    static IntPtr Field(string name) { return (IntPtr)typeof(WindowedMapBridge).GetField(name,BindingFlags.NonPublic|BindingFlags.Static).GetValue(null); }
    static object BridgeCall(string name, params object[] arguments)
    {
        return typeof(WindowedMapBridge).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, arguments);
    }
    static void CheckChildBounds(IntPtr parent, IntPtr child, int x, int y, int width, int height)
    {
        WindowedMapBridge.Rect frame, bounds;
        if (!GetWindowRect(parent, out frame) || !GetWindowRect(child, out bounds))
            throw new Exception("Cannot read menu edit test bounds");
        Eq(bounds.Left - frame.Left, x, "menu edit left");
        Eq(bounds.Top - frame.Top, y, "menu edit top");
        Eq(bounds.Right - bounds.Left, width, "menu edit width");
        Eq(bounds.Bottom - bounds.Top, height, "menu edit height");
    }
    static void CheckMenuEdit()
    {
        var viewField = typeof(WindowedMapBridge).GetField("viewWindow", BindingFlags.NonPublic | BindingFlags.Static);
        IntPtr editClass = Marshal.StringToHGlobalAnsi("EDIT"), edit = IntPtr.Zero;
        using (var parent = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None })
        {
            try
            {
                viewField.SetValue(null, parent.Handle);
                edit = (IntPtr)BridgeCall("CreateWindow", 0u, editClass, IntPtr.Zero, 0x50810001u,
                    396, 346, 300, 16, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                CheckChildBounds(parent.Handle, edit, 634, 519, 450, 24);
                int originalHeight = MenuEditFontHeight(edit);

                // The engine updates the logical position with SWP_NOSIZE.
                Eq((bool)BridgeCall("PositionWindow", edit, IntPtr.Zero, 400, 352, 0, 0, 0x215u) ? 1 : 0, 1, "native edit move");
                CheckChildBounds(parent.Handle, edit, 640, 528, 450, 24);
                SendMessageA(edit, 0xc2, new IntPtr(1), "New Portugal"); // EM_REPLACESEL
                CheckMenuEditPresentation(edit);

                Set("Layout", new HdLayout(3440, 1440, 1, 1, .2, 2));
                BridgeCall("RelayoutMenuEdits");
                CheckChildBounds(parent.Handle, edit, 1720, 845, 720, 38);
                Eq(MenuEditFontHeight(edit) > originalHeight ? 1 : 0, 1, "menu edit font grows with the canvas");
                var text = new StringBuilder(32);
                GetWindowTextA(edit, text, text.Capacity);
                Eq(text.ToString() == "New Portugal" ? 1 : 0, 1, "menu relayout preserves native edit contents");

                Set("Layout", new HdLayout(800, 600, 1, 1, .2, 3));
                BridgeCall("RelayoutMenuEdits");
                CheckChildBounds(parent.Handle, edit, 400, 352, 300, 16);
            }
            finally
            {
                if (edit != IntPtr.Zero)
                {
                    BridgeCall("TrackChildDestruction", 0x210u, new IntPtr(2), edit);
                    DestroyWindow(edit);
                }
                viewField.SetValue(null, IntPtr.Zero);
                Set("Layout", new HdLayout(1280, 900, 1, 1, .2, 1));
                Marshal.FreeHGlobal(editClass);
            }
        }
    }
    static int MenuEditFontHeight(IntPtr edit)
    {
        IntPtr data = Marshal.AllocHGlobal(60);
        try
        {
            IntPtr font = SendMessageW(edit, 0x31, IntPtr.Zero, IntPtr.Zero);
            if (GetObjectA(font, 60, data) != 60) throw new Exception("Cannot read edit font.");
            return Math.Abs(Marshal.ReadInt32(data));
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    static void CheckUiText()
    {
        IntPtr info = Marshal.AllocHGlobal(40), text = Marshal.StringToHGlobalAnsi("Orders");
        IntPtr rect = Marshal.AllocHGlobal(16), dc = CreateCompatibleDC(IntPtr.Zero);
        IntPtr bitmap = IntPtr.Zero, previous = IntPtr.Zero;
        using (var font = new Font("Arial", 18, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            IntPtr selected = font.ToHfont(), oldFont = SelectObject(dc, selected);
            try
            {
                Marshal.Copy(new[] { 40, 800, 600, 0x00100001, 0, 0, 0, 0, 0, 0 }, 0, info, 10);
                IntPtr bits;
                bitmap = CreateDIBSection(dc, info, 0, out bits, IntPtr.Zero, 0);
                previous = SelectObject(dc, bitmap);
                IntPtr ui = Field("uiDc");
                var label = new WindowedMapBridge.Rect { Left = 80, Top = 40, Right = 250, Bottom = 70 };
                Marshal.StructureToPtr(label, rect, false);
                PatBlt(dc, 0, 0, 800, 600, 0x42);
                SetTextColor(dc, 0xffffff);
                SetBkMode(dc, 1);
                Eq(UiTextRenderer.Capture(dc, text, -1, rect, 0x810) > 0 ? 1 : 0, 1, "original UI paint runs");
                BitBlt(ui, 0, 0, 800, 600, dc, 0, 0, 0xcc0020);
                IntPtr clean = UiTextRenderer.Prepare(ui);
                Eq(clean != ui ? 1 : 0, 1, "published text gets a clean backing");
                using (var output = new Bitmap(540, 160))
                using (Graphics display = Graphics.FromImage(output))
                {
                    IntPtr target = display.GetHdc();
                    try { Eq(UiTextRenderer.Draw(target, new PixelRect(0, 0, 540, 160), 0, 0, 270, 80) ? 1 : 0, 1, "text redraws at destination scale"); }
                    finally { display.ReleaseHdc(target); }
                    bool gray = false;
                    for (int y = 80; y < 140; ++y)
                        for (int x = 160; x < 330; ++x)
                        {
                            Color pixel = output.GetPixel(x, y);
                            gray |= pixel.R == pixel.G && pixel.G == pixel.B && pixel.R > 0 && pixel.R < 255;
                        }
                    Eq(gray ? 1 : 0, 1, "final-resolution glyphs contain grayscale edge pixels");
                }
                PatBlt(ui, 80, 40, 170, 30, 0xff0062);
                UiTextRenderer.Invalidate();
                Eq(UiTextRenderer.Prepare(ui) == ui ? 1 : 0, 1, "overwritten text never reappears");
                Eq((int)GetPixel(ui, 90, 50), 0xffffff, "overwriting game artwork stays visible");
            }
            finally
            {
                UiTextRenderer.Release();
                if (previous != IntPtr.Zero) SelectObject(dc, previous);
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                SelectObject(dc, oldFont);
                DeleteObject(selected);
                DeleteDC(dc);
                Marshal.FreeHGlobal(rect);
                Marshal.FreeHGlobal(text);
                Marshal.FreeHGlobal(info);
            }
        }
    }
    static void CheckMenuEditPresentation(IntPtr edit)
    {
        using (Graphics ui = Graphics.FromHdc(Field("uiDc"))) ui.Clear(Color.Red);
        using (var screen = new Bitmap(1280, 900))
        using (Graphics output = Graphics.FromImage(screen))
        {
            IntPtr dc = output.GetHdc();
            try
            {
                // The native editor has already drawn onto the destination. A
                // parent redraw after a keystroke or hover must preserve it.
                Eq((int)SetPixel(dc, 850, 540, 0xff0000), 0xff0000, "seed native editor pixel");
                for (int frame = 0; frame < 2; frame++)
                {
                    WindowedMapBridge.PresentFrame(dc, false);
                    Eq((int)GetPixel(dc, 850, 540), 0xff0000, "menu repaint keeps the native editor pixels");
                    Eq((int)GetPixel(dc, 639, 540), 0xff, "menu repaint updates the pixel beside the editor");
                }
                ShowWindow(edit, 0); // SW_HIDE
                WindowedMapBridge.PresentFrame(dc, false);
                Eq((int)GetPixel(dc, 850, 540), 0xff, "hidden editor area repaints on the same destination DC");
                ShowWindow(edit, 8); // SW_SHOWNA
            }
            finally { output.ReleaseHdc(dc); }
        }
    }
    static void CheckPromptPlacement()
    {
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Static;
        var gameField = typeof(WindowedMapBridge).GetField("gameWindow", fields);
        var viewField = typeof(WindowedMapBridge).GetField("viewWindow", fields);
        var loopField = typeof(WindowedMapBridge).GetField("originalPromptLoop", fields);
        using (var game = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, ClientSize = new Size(1280, 900) })
        using (var view = new System.Windows.Forms.Panel { Parent = game, Bounds = new Rectangle(10, 20, 1260, 860) })
        using (var prompt = new System.Windows.Forms.Panel { Parent = view, Bounds = new Rectangle(106, 165, 374, 298) })
        {
            IntPtr nativeWindow = Marshal.AllocHGlobal(0x20);
            try
            {
                gameField.SetValue(null, game.Handle);
                viewField.SetValue(null, view.Handle);
                Marshal.WriteIntPtr(nativeWindow, 0x1c, prompt.Handle);
                Func<IntPtr, uint, int> nativeLoop = delegate(IntPtr self, uint flags)
                {
                    Eq(self == nativeWindow ? 1 : 0, 1, "original prompt receives native owner");
                    Eq((int)flags, 42, "original prompt receives modal flags");
                    CheckChildBounds(game.Handle, prompt.Handle, 453, 301, 374, 298);

                    // A native coordinate update cannot send an open prompt
                    // back to the original 800x600 position.
                    BridgeCall("PositionWindow", prompt.Handle, IntPtr.Zero, 106, 165, 0, 0, 0x215u);
                    CheckChildBounds(game.Handle, prompt.Handle, 453, 301, 374, 298);

                    game.ClientSize = new Size(1920, 1080);
                    BridgeCall("ResizeFromWindow", true);
                    CheckChildBounds(game.Handle, prompt.Handle, 773, 391, 374, 298);
                    return 73;
                };
                loopField.SetValue(null, Delegate.CreateDelegate(loopField.FieldType, nativeLoop.Target, nativeLoop.Method));
                Eq((int)BridgeCall("RunCenteredPrompt", nativeWindow, 42u), 73, "original prompt result preserved");

                BridgeCall("PositionWindow", prompt.Handle, IntPtr.Zero, 106, 165, 0, 0, 0x215u);
                CheckChildBounds(view.Handle, prompt.Handle, 106, 165, 374, 298);
            }
            finally
            {
                Marshal.FreeHGlobal(nativeWindow);
                loopField.SetValue(null, null);
                viewField.SetValue(null, IntPtr.Zero);
                gameField.SetValue(null, IntPtr.Zero);
                Layout(new HdLayout(1280, 900, 1, 1, .2, 1));
            }
        }
    }
    static int[] CopyPixels()
    {
        GdiFlush();using(Bitmap image=Bitmap.FromHbitmap(Field("mapBitmap"))) {
            BitmapData data=image.LockBits(new Rectangle(10,58,197,171),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {int[] pixels=new int[197*171];for(int y=0;y<171;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,y*197,197);return pixels;}
            finally {image.UnlockBits(data);}
        }
    }
    static void CheckNativeBitmapCopies(IntPtr info)
    {
        foreach(int format in new[]{16,17,32})foreach(int orientation in new[]{1,-1}) {
            int bpp=format==17?16:format,pitch=((211*bpp+31)/32)*4;
            for(int i=0;i<64;i++)Marshal.WriteByte(info,i,0);
            Marshal.WriteInt32(info,40);Marshal.WriteInt32(info,4,211);Marshal.WriteInt32(info,8,orientation*181);
            Marshal.WriteInt16(info,12,1);Marshal.WriteInt16(info,14,(short)bpp);
            if(format==17){Marshal.WriteInt32(info,16,3);Marshal.WriteInt32(info,40,0xf800);Marshal.WriteInt32(info,44,0x7e0);Marshal.WriteInt32(info,48,0x1f);}
            IntPtr pixels,bitmap=CreateDIBSection(Field("mapDc"),info,0,out pixels,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero)throw new Exception("Cannot create native bitmap fixture");
            try {
                byte[] source=new byte[pitch*181];for(int i=0;i<source.Length;i++)source[i]=(byte)((i*97+i/41)%251);Marshal.Copy(source,0,pixels,source.Length);
                WindowedMapBridge.PresentNativeMapDib(pixels,info,3,2,197,171,10,58);int[] expected=CopyPixels();
                Eq(WindowedMapBridge.PresentNativeMapBitmap(bitmap,3,2,197,171,10,58)?1:0,1,"native bitmap copy succeeds");
                int[] actual=CopyPixels();for(int i=0;i<actual.Length;i++)if((actual[i]&0xffffff)!=(expected[i]&0xffffff))throw new Exception("Native bitmap pixel mismatch at "+i+" format="+format+" orientation="+orientation+" actual="+actual[i].ToString("X8")+" expected="+expected[i].ToString("X8"));checks++;
                byte[] after=new byte[source.Length];Marshal.Copy(pixels,after,0,after.Length);for(int i=0;i<after.Length;i++)if(after[i]!=source[i])throw new Exception("Borrowed bitmap was modified");checks++;
                IntPtr owner=CreateCompatibleDC(Field("mapDc")),previous=SelectObject(owner,bitmap);
                if(previous==IntPtr.Zero)throw new Exception("Native bitmap remained selected after copy");
                try {Eq(WindowedMapBridge.PresentNativeMapBitmap(bitmap,3,2,197,171,10,58)?1:0,0,"bitmap already selected elsewhere uses original fallback");}
                finally {SelectObject(owner,previous);DeleteDC(owner);}
                WindowedMapBridge.NativeBitmapCopy=false;
                try {Eq(WindowedMapBridge.PresentNativeMapBitmap(bitmap,3,2,197,171,10,58)?1:0,0,"diagnostic switch retains original conversion path");}
                finally {WindowedMapBridge.NativeBitmapCopy=true;}
            }
            finally {DeleteObject(bitmap);}
        }
    }
    static void Layout(HdLayout layout)
    {
        Set("ClientWidth",layout.Width);Set("ClientHeight",layout.Height);Set("Layout",layout);
        typeof(WindowedMapBridge).GetMethod("ReplaceMapBacking",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{layout.Width,layout.Height});
    }
    static void CheckAnimatedMapBlits()
    {
        var layout = new HdLayout(1280, 900, 1, 1, .2, 49);
        Layout(layout);
        var viewField = typeof(WindowedMapBridge).GetField("viewWindow", BindingFlags.NonPublic | BindingFlags.Static);
        using (var view = new System.Windows.Forms.Form())
        using (var source = new Bitmap(2, 2))
        using (var frame = new Bitmap(layout.Width, layout.Height))
        using (Graphics sprite = Graphics.FromImage(source))
        using (Graphics output = Graphics.FromImage(frame))
        {
            viewField.SetValue(null, view.Handle);
            IntPtr windowDc = GetDC(view.Handle);
            try
            {
                const int x = 810, y = 674;
                using (Graphics terrain = Graphics.FromHdc(Field("mapDc"))) terrain.Clear(Color.DarkGreen);
                foreach (Color phase in new[] { Color.Gold, Color.DarkGreen, Color.Coral })
                {
                    IntPtr spriteDc = sprite.GetHdc();
                    WindowedMapBridge.BeginMapDraw();
                    try
                    {
                        uint color = (uint)(phase.R | phase.G << 8 | phase.B << 16);
                        SetPixel(spriteDc, 0, 0, color);
                        Eq((bool)BridgeCall("CaptureBitBlt", windowDc, x, y, 1, 1, spriteDc, 0, 0, 0x00cc0020u) ? 1 : 0, 1, "capture the native unit update");
                        Eq((int)GetPixel(Field("mapDc"), x, y), (int)color, "native unit update was written to the map backing");
                    }
                    finally { WindowedMapBridge.EndMapDraw(false); sprite.ReleaseHdc(spriteDc); }
                    IntPtr destination = output.GetHdc();
                    try { WindowedMapBridge.PresentFrame(destination, true); }
                    finally { output.ReleaseHdc(destination); }
                    int pixel = frame.GetPixel(layout.Map.Left + x - 10, layout.Map.Top + y - 58).ToArgb();
                    Eq(pixel & 0xffffff, phase.ToArgb() & 0xffffff, "blink and successive frames appear at native tile pitch beyond 800x600");
                }
            }
            finally { ReleaseDC(view.Handle, windowDc); viewField.SetValue(null, IntPtr.Zero); }
        }
        BridgeCall("ReleaseMapSkin");
    }
    static IntPtr WheelPosition(IntPtr window, int x, int y)
    {
        var point = new WindowedMapBridge.Point { X = x, Y = y };
        if (!ClientToScreen(window, ref point)) throw new Exception("Cannot locate wheel fixture.");
        return new IntPtr((point.Y << 16) | (point.X & 0xffff));
    }
    static void CheckSidebarMouseOwnership()
    {
        var layout = new HdLayout(1280, 900, 1, 1, .2, 73);
        PixelRect map = layout.Map;
        Layout(layout);
        var procedure = typeof(WindowedMapBridge).GetField("viewProcedure", BindingFlags.NonPublic | BindingFlags.Static);
        var mapSideOfSeam = new WindowedMapBridge.Point { X = map.Right - 7, Y = map.Top + 245 };
        var toolbarPoint = new IntPtr(((map.Top + 245) << 16) | (map.Right + 11));
        var mapPoint = new IntPtr((mapSideOfSeam.Y << 16) | mapSideOfSeam.X);
        int toolbarPresses = 0, toolbarReleases = 0, mapEvents = 0;
        MouseProcedure original = delegate(IntPtr window, uint message, IntPtr wp, IntPtr lp)
        {
            if (message == 0x201)
            {
                Eq(unchecked((short)lp.ToInt32()) >= 586 ? 1 : 0, 1, "Builder toolbar receives the press at its native sidebar coordinate");
                Eq(WindowedMapBridge.CursorToLogical(mapSideOfSeam, true).X, -1000, "toolbar tracking cannot poll the adjacent map proxy");
                Eq(WindowedMapBridge.EdgeScrollInputBlocked() ? 1 : 0, 1, "toolbar tracking suppresses edge scrolling");
                toolbarPresses++;
            }
            if (message == 0x202) toolbarReleases++;
            return IntPtr.Zero;
        };
        using (var view = new System.Windows.Forms.Form())
        {
            procedure.SetValue(null, Marshal.GetFunctionPointerForDelegate(original));
            WindowedMapBridge.MapActive = delegate { return true; };
            WindowedMapBridge.MapMouseMessage = NativeMapInput.HandleMouse;
            WindowedMapBridge.MapCursorToProxy = delegate(int x, int y) { return new WindowedMapBridge.Point { X = 577, Y = 250 }; };
            NativeMapInput.SetActiveMap(new IntPtr(1));
            NativeMapInput.SetMapBounds(map.Left, map.Top, map.Width, map.Height);
            NativeMapInput.OriginalMouseDispatch = delegate { mapEvents++; return IntPtr.Zero; };
            try
            {
                BridgeCall("ViewProcedure", view.Handle, 0x201u, new IntPtr(1), mapPoint);
                BridgeCall("ViewProcedure", view.Handle, 0x201u, new IntPtr(1), toolbarPoint);
                Eq(toolbarPresses, 1, "a lost map button-up cannot steal the next Builder toolbar press");
                BridgeCall("ViewProcedure", view.Handle, 0x200u, new IntPtr(1), mapPoint);
                BridgeCall("ViewProcedure", view.Handle, 0x202u, IntPtr.Zero, mapPoint);
                Eq(toolbarReleases, 1, "toolbar keeps the release when the pointer crosses the map edge");
                Eq(mapEvents, 1, "toolbar tracking never dispatches map orders");
                Eq(WindowedMapBridge.CursorToLogical(mapSideOfSeam, true).X, 577, "map hover resumes after toolbar release");

                BridgeCall("ViewProcedure", view.Handle, 0x201u, new IntPtr(1), mapPoint);
                BridgeCall("ViewProcedure", view.Handle, 0x202u, IntPtr.Zero, toolbarPoint);
                Eq(mapEvents, 3, "map tracking still receives a captured release over the sidebar");
                BridgeCall("ViewProcedure", view.Handle, 0x201u, new IntPtr(1), toolbarPoint);
                BridgeCall("ViewProcedure", view.Handle, 0x215u, IntPtr.Zero, IntPtr.Zero);
                Eq(WindowedMapBridge.CursorToLogical(mapSideOfSeam, true).X, 577, "native capture loss clears toolbar tracking");
                foreach (uint flag in new uint[] { 0x04, 0x08, 0x10 })
                    Eq(WindowedMapBridge.WindowTracksPointer(flag, IntPtr.Zero) ? 1 : 0, 1, "Windows menu mode suppresses edge scrolling");
                Eq(WindowedMapBridge.WindowTracksPointer(0, view.Handle) ? 1 : 0, 1, "native mouse capture suppresses edge scrolling");
                Eq(WindowedMapBridge.WindowTracksPointer(0x01, IntPtr.Zero) ? 1 : 0, 0, "blinking caret alone allows edge scrolling");
            }
            finally
            {
                procedure.SetValue(null, IntPtr.Zero);
                WindowedMapBridge.MapActive = null;
                WindowedMapBridge.MapMouseMessage = null;
                WindowedMapBridge.MapCursorToProxy = null;
                NativeMapInput.Clear();
                NativeMapInput.OriginalMouseDispatch = null;
                GC.KeepAlive(original);
            }
        }
    }
    static void CheckSmoothMapScroll()
    {
        var layout = new HdLayout(1281, 902, 1, 1, .2, 72);
        PixelRect map = layout.Map;
        Layout(layout);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var viewField = typeof(WindowedMapBridge).GetField("viewWindow", flags);
        var zoomSetter = typeof(WindowedMapBridge).GetProperty("MapZoomLevel", flags).GetSetMethod(true);
        using (var view = new System.Windows.Forms.Form())
        using (var frame = new Bitmap(layout.Width, layout.Height))
        using (Graphics graphics = Graphics.FromImage(frame))
        {
            viewField.SetValue(null, view.Handle);
            try
            {
                WindowedMapBridge.MapFrameReady();
                Eq(WindowedMapBridge.PrepareMapScroll() ? 1 : 0, 1, "completed map can allocate scrolling coverage");
                foreach (int zoom in new[] { MapZoomGeometry.Native, MapZoomGeometry.Maximum })
                foreach (int dx in new[] { -64, 64 })
                foreach (int dy in new[] { -64, 64 })
                {
                    zoomSetter.Invoke(null, new object[] { zoom });
                    int width = MapZoomGeometry.NativeExtent(map.Width, zoom), height = MapZoomGeometry.NativeExtent(map.Height, zoom);
                    PixelRect coverage = MapScrollGeometry.Coverage(width, height, dx, dy);
                    using (var native = new Bitmap(coverage.Width, coverage.Height))
                    {
                        using (Graphics fill = Graphics.FromImage(native)) fill.Clear(Color.DarkGreen);
                        IntPtr bitmap = native.GetHbitmap();
                        try
                        {
                            Eq(WindowedMapBridge.PresentNativeMapBitmap(bitmap, 0, 0, coverage.Width, coverage.Height,
                                10 + coverage.Left, 58 + coverage.Top, true) ? 1 : 0, 1, "capture the new camera plus its guard tiles");
                        }
                        finally { DeleteObject(bitmap); }
                    }

                    int sx = MapScrollGeometry.RemainingPixels(dx, MapScrollGeometry.DurationMs / 2),
                        sy = MapScrollGeometry.RemainingPixels(dy, MapScrollGeometry.DurationMs / 2);
                    Eq(sx, dx / 2, "scroll advances through intermediate X positions");
                    Eq(sy, dy / 2, "scroll advances through intermediate Y positions");
                    SetPixel(Field("mapDc"), 10 + 100, 58 + 100, 0x005dff);
                    IntPtr destination = graphics.GetHdc();
                    try
                    {
                        BridgeCall("ComposeFrameAt", destination, true, new WindowedMapBridge.Point { X = sx, Y = sy });
                        foreach (int x in new[] { map.Left, map.Right - 1 })
                        foreach (int y in new[] { map.Top, map.Bottom - 1 })
                            Eq((int)GetPixel(destination, x, y), 0x006400, "intermediate diagonal scroll covers every corner");
                        int xMoved = map.Left + MapScrollGeometry.DisplayOffset(100 + sx, zoom);
                        int yMoved = map.Top + MapScrollGeometry.DisplayOffset(100 + sy, zoom);
                        Eq((int)GetPixel(destination, xMoved, yMoved), 0x005dff, "live unit draw follows the scrolling map");
                    }
                    finally { graphics.ReleaseHdc(destination); }
                }
                Eq(MapScrollGeometry.WrappedDelta(0, 6848), 64, "scroll across the eastern seam moves one tile");
                Eq(MapScrollGeometry.WrappedDelta(6848, 0), -64, "scroll across the western seam moves one tile");
                Eq(MapScrollGeometry.RemainingPixels(64, MapScrollGeometry.DurationMs), 0, "scroll reaches its native camera destination");
                WindowedMapBridge.AnimateMapScroll(64, 64);
                Eq(WindowedMapBridge.IsMapScrolling ? 1 : 0, 1, "a scroll starts the window timer");
                Eq(NativeMapInput.DisplayedScrollOffset.X, 128, "pointer still sees the old camera before the first frame at 2x");
                long expired = System.Diagnostics.Stopwatch.GetTimestamp() - System.Diagnostics.Stopwatch.Frequency;
                typeof(WindowedMapBridge).GetField("scrollStarted", flags).SetValue(null, expired);
                IntPtr finalFrame = graphics.GetHdc();
                try { WindowedMapBridge.PresentFrame(finalFrame, true); }
                finally { graphics.ReleaseHdc(finalFrame); }
                Eq(WindowedMapBridge.IsMapScrolling ? 1 : 0, 0, "the final frame stops the scroll timer");
                Eq(NativeMapInput.DisplayedScrollOffset.X, 0, "pointer uses the final camera after presentation");
            }
            finally
            {
                BridgeCall("ReleaseScrollBacking");
                typeof(WindowedMapBridge).GetField("presentQueued", flags).SetValue(null, false);
                viewField.SetValue(null, IntPtr.Zero);
                zoomSetter.Invoke(null, new object[] { MapZoomGeometry.Native });
                BridgeCall("ReleaseMapSkin");
            }
        }
    }
    static void CheckMapWheelZoom()
    {
        var layout = new HdLayout(1281, 902, 1, 1, .2, 71);
        PixelRect map = layout.Map;
        Layout(layout);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var viewField = typeof(WindowedMapBridge).GetField("viewWindow", flags);
        var queued = typeof(WindowedMapBridge).GetField("presentQueued", flags);
        bool active = true;
        int zoomChanges = 0, redraws = 0, deltaX = 0, deltaY = 0;
        WindowedMapBridge.MapActive = delegate { return active; };
        WindowedMapBridge.MapZoomChanged = delegate(int x, int y) { deltaX += x; deltaY += y; zoomChanges++; };
        WindowedMapBridge.RenderMap = delegate { redraws++; WindowedMapBridge.MapFrameReady(); };
        using (var view = new System.Windows.Forms.Form { Location = new Point(-230, 140), StartPosition = System.Windows.Forms.FormStartPosition.Manual })
        using (var frame = new Bitmap(layout.Width, layout.Height))
        using (Graphics graphics = Graphics.FromImage(frame))
        {
            viewField.SetValue(null, view.Handle);
            try
            {
                IntPtr inside = WheelPosition(view.Handle, map.Left + 371, map.Top + 217);
                IntPtr sidebar = WheelPosition(view.Handle, map.Right, map.Top + 50);
                var notch = new IntPtr(120 << 16);
                Eq(WindowedMapBridge.HandleMapWheelMessage(notch, sidebar) ? 1 : 0, 0, "wheel over sidebar passes to native UI");
                active = false;
                Eq(WindowedMapBridge.HandleMapWheelMessage(notch, inside) ? 1 : 0, 0, "overview or management page keeps wheel input");
                active = true;
                Eq(WindowedMapBridge.HandleMapWheelMessage(new IntPtr((120 << 16) | 1), inside) ? 1 : 0, 0, "wheel does not interrupt a drag");
                BridgeCall("ViewProcedure", view.Handle, 0x20au, new IntPtr(60 << 16), inside);
                Eq(WindowedMapBridge.MapZoomLevel, 4, "high-resolution wheel waits for a full step");

                IntPtr backing = Field("mapDc");
                for (int x = 0; x < map.Width; x++) SetPixel(backing, 10 + x, 58, (uint)(0x410000 + x));
                for (int y = 1; y < map.Height; y++) SetPixel(backing, 10, 58 + y, (uint)(0x510000 + y));
                for (int level = 5; level <= 8; level++)
                {
                    BridgeCall("GameProcedure", view.Handle, 0x20au, level == 5 ? new IntPtr(60 << 16) : notch, inside);
                    Eq(WindowedMapBridge.MapZoomLevel, level, "wheel increases the map by one quarter");
                    BridgeCall("EnsureMapFrame");
                    Eq(redraws, level - 4, "zoom forces a fresh map before presentation or input");
                    IntPtr destination = graphics.GetHdc();
                    try
                    {
                        WindowedMapBridge.ComposeFrame(destination, true);
                        for (int x = 0; x < map.Width; x++)
                            Eq((int)GetPixel(destination, map.Left + x, map.Top), 0x410000 + MapZoomGeometry.SourcePixel(x, map.Width, level),
                                "rendered row matches zoomed hit-testing");
                        for (int y = 2; y < map.Height; y++)
                            Eq((int)GetPixel(destination, map.Left, map.Top + y), 0x510000 + MapZoomGeometry.SourcePixel(y, map.Height, level),
                                "rendered column matches zoomed hit-testing");
                    }
                    finally { graphics.ReleaseHdc(destination); }
                }
                Eq(deltaX, 186, "2x camera anchor uses the wheel's client X");
                Eq(deltaY, 109, "2x camera anchor uses the wheel's client Y");
                Eq(WindowedMapBridge.HandleMapWheelMessage(notch, inside) ? 1 : 0, 1, "wheel at max stays inside the map");
                Eq(zoomChanges, 4, "maximum zoom avoids an unnecessary redraw");
                BridgeCall("ViewProcedure", view.Handle, 0x20au, new IntPtr(-600 << 16), inside);
                Eq(WindowedMapBridge.MapZoomLevel, 4, "fast wheel reversal clamps at 1x");
                Eq(deltaX, 0, "reversing zoom restores the X anchor");
                Eq(deltaY, 0, "reversing zoom restores the Y anchor");
            }
            finally
            {
                viewField.SetValue(null, IntPtr.Zero);
                queued.SetValue(null, false);
                typeof(WindowedMapBridge).GetProperty("MapZoomLevel", flags).GetSetMethod(true)
                    .Invoke(null, new object[] { MapZoomGeometry.Native });
                WindowedMapBridge.MapActive = null;
                WindowedMapBridge.MapZoomChanged = null;
                WindowedMapBridge.RenderMap = null;
                BridgeCall("ReleaseMapSkin");
            }
        }
    }
    static int NativePaneIsShown(IntPtr map) { return 1; }
    static void CheckNativeZoomComposition()
    {
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Static;
        var activeMap = typeof(NativeMapRenderer).GetField("active", fields);
        var installed = typeof(NativeMapInput).GetField("installed", fields);
        var visibility = typeof(NativeMapInput).GetField("isShown", fields);
        var compositorMaps = typeof(WindowedMapBridge).GetProperty("Active", fields);
        var layout = new HdLayout(2068, 1503, 1, 1, .2, 70);
        Layout(layout);
        IntPtr map = Marshal.AllocHGlobal(0x30);
        try
        {
            Marshal.WriteInt32(map, 0x703900);
            installed.SetValue(null, true);
            visibility.SetValue(null, Delegate.CreateDelegate(visibility.FieldType,
                typeof(VerifyWindowBridge).GetMethod("NativePaneIsShown", fields)));
            activeMap.SetValue(null, map);
            NativeMapInput.SetActiveMap(map);
            WindowedMapBridge.MapActive = NativeMapRenderer.IsActive;
            using (Graphics overview = Graphics.FromHdc(Field("uiDc"))) overview.Clear(Color.SteelBlue);
            using (Graphics detail = Graphics.FromHdc(Field("mapDc"))) detail.Clear(Color.DarkGreen);
            using (var frame = new Bitmap(layout.Width, layout.Height))
            using (Graphics output = Graphics.FromImage(frame))
            {
                foreach (bool detailVisible in new[] { true, false, true })
                {
                    Marshal.WriteInt32(map, 0x24, detailVisible ? 10 : -1000);
                    Marshal.WriteInt32(map, 0x28, detailVisible ? 58 : -1000);
                    bool drawDetail = (bool)compositorMaps.GetValue(null, null);
                    IntPtr dc = output.GetHdc();
                    try { WindowedMapBridge.PresentFrame(dc, drawDetail); }
                    finally { output.ReleaseHdc(dc); }
                    Eq(frame.GetPixel(layout.Width / 2, layout.Height / 2).ToArgb() & 0xffffff,
                        detailVisible ? 0x006400 : 0x4682b4, "zoom selects the current native map on the first frame");
                    var magnifier = WindowedMapBridge.LogicalToPhysical(new WindowedMapBridge.Point { X = 634, Y = 26 }, drawDetail);
                    var click = WindowedMapBridge.PhysicalToLogical(magnifier, drawDetail);
                    Eq(Math.Abs(click.X - 634) <= 1 && Math.Abs(click.Y - 26) <= 1 ? 1 : 0, 1,
                        "the magnifier remains clickable in both views");
                }
            }
        }
        finally
        {
            WindowedMapBridge.MapActive = null;
            activeMap.SetValue(null, IntPtr.Zero);
            NativeMapInput.Clear();
            installed.SetValue(null, false);
            visibility.SetValue(null, null);
            Marshal.FreeHGlobal(map);
            BridgeCall("ReleaseMapSkin");
        }
    }
    static void CheckSinglePublish(bool active)
    {
        // An enhanced-metafile DC records the commands that reach the visible
        // destination. Hundreds of background/control draws must stay offscreen.
        IntPtr recording=CreateEnhMetaFileW(IntPtr.Zero,null,IntPtr.Zero,null);
        if(recording==IntPtr.Zero)throw new Exception("Cannot record presentation");
        IntPtr metafile;
        try { WindowedMapBridge.PresentFrame(recording,active); }
        finally { metafile=CloseEnhMetaFile(recording); }
        if(metafile==IntPtr.Zero)throw new Exception("Cannot close presentation recording");
        try {
            int commands=0,blits=0;
            MetaRecord inspect=delegate(IntPtr dc,IntPtr handles,IntPtr record,int count,IntPtr data) {
                int type=Marshal.ReadInt32(record);
                if(type!=1 && type!=14) { commands++;if(type==76)blits++; }
                return 1;
            };
            if(!EnumEnhMetaFile(IntPtr.Zero,metafile,inspect,IntPtr.Zero,IntPtr.Zero))throw new Exception("Cannot enumerate presentation recording");
            Eq(commands,1,"completed frame is the only visible drawing command");
            Eq(blits,1,"completed frame publishes with one BitBlt");
        }
        finally { DeleteEnhMetaFile(metafile); }
    }
    static void CheckFrameTrim(Bitmap output, HdLayout layout)
    {
        if (layout.Top.Left > 0 && layout.Top.Right < layout.Map.Right)
        {
            int x = layout.Edge(8), topY = layout.Edge(41), bottomY = layout.Bottom.Top + layout.Edge(14);
            Eq(output.GetPixel(x, topY).ToArgb() & 0xffffff, 0xffd700, "status ornament anchors at the window edge");
            Eq(output.GetPixel(layout.Top.Left + x, topY).ToArgb() & 0xffffff, 0x001622, "status filler excludes the ornament even without the original artwork");
            Eq(output.GetPixel(x, bottomY).ToArgb() & 0xffffff, 0xff4500, "footer end anchors at the window edge");
            Eq(output.GetPixel(layout.Bottom.Left + x, bottomY).ToArgb() & 0xffffff, 0x32648c, "footer end is absent from the center join");
            GeometryPoint status = layout.UiToPhysical(110, 41, true);
            Eq(output.GetPixel((int)status.X, (int)status.Y).ToArgb() & 0xffffff, 0xffd700, "live status remains in its original control pane");
        }
        GeometryPoint basePosition = layout.UiToPhysical(593, 522, true);
        Eq(output.GetPixel((int)basePosition.X, (int)basePosition.Y).ToArgb() & 0xffffff, 0x800080, "sidebar molding moves with its column base");
        if (layout.SidebarFooter.Top > layout.Edge(528))
            Eq(output.GetPixel((int)basePosition.X, layout.Edge(522)).ToArgb() & 0xffffff, 0x32648c, "sidebar shaft continues through the old molding position");
        if (layout.Map.Height > 512)
        {
            for (int y = layout.Map.Top + 64; y < layout.Map.Bottom - 60; y++)
                if ((output.GetPixel(layout.Map.Left / 2, y).ToArgb() & 0xffffff) == 0xffffff)
                    throw new Exception("Expanded map edge repeats the cached unit sprite");
            checks++;
        }
    }
    static void CheckStatusTextDoesNotRepeat(string gameDirectory)
    {
        BridgeCall("ReleaseMapSkin");
        try
        {
            int[,] sizes = { {3840, 2089}, {3840, 2089}, {1415, 956} };
            Brush[] captions = { Brushes.Gold, Brushes.OrangeRed, Brushes.Lime };
            for (int i = 0; i < captions.Length; i++)
            {
                var layout = new HdLayout(sizes[i,0], sizes[i,1], 1, 1, .2, 71 + i);
                if (i != 1) Layout(layout);
                using (Graphics native = Graphics.FromHdc(Field("uiDc")))
                {
                    native.Clear(Color.FromArgb(12, 32, 42));
                    // The first caption covers the original status rail's tile source.
                    native.FillRectangle(captions[i], 36, 36, 48, 9);
                }
                if (i == 0 && gameDirectory != null)
                {
                    WindowedMapBridge.CaptureMapSkin(Field("frameDc"), gameDirectory);
                    Eq((int)GetPixel(Field("skinDc"), 55, 40), 0x393100, "the status band uses the original cloth from the installed backdrop");
                }
                using (var frame = new Bitmap(layout.Width, layout.Height))
                using (Graphics output = Graphics.FromImage(frame))
                {
                    IntPtr dc = output.GetHdc();
                    try { WindowedMapBridge.PresentFrame(dc, true); }
                    finally { output.ReleaseHdc(dc); }
                    int expectedColor = ((SolidBrush)captions[i]).Color.ToArgb() & 0xffffff;
                    int y = layout.Edge(40), segments = 0;
                    bool inCaption = false;
                    for (int x = 0; x < layout.Map.Right; x++)
                    {
                        bool currentCaption = (frame.GetPixel(x, y).ToArgb() & 0xffffff) == expectedColor;
                        if (currentCaption && !inCaption) segments++;
                        inCaption = currentCaption;
                        if (currentCaption && (x < layout.Top.Left || x >= layout.Top.Right))
                            throw new Exception("Status text leaked into a rail extension.");
                    }
                    Eq(segments, 1, "live status text renders once through initial paint, update, and resize");
                    for (int stale = 0; stale < i; stale++)
                    {
                        int staleColor = ((SolidBrush)captions[stale]).Color.ToArgb() & 0xffffff;
                        for (int x = 0; x < layout.Map.Right; x++)
                            if ((frame.GetPixel(x, y).ToArgb() & 0xffffff) == staleColor)
                                throw new Exception("A previous status caption remained in the cached rail.");
                        checks++;
                    }
                }
            }
        }
        finally { BridgeCall("ReleaseMapSkin"); }
    }
    static void WriteMapFrameResource(string path, bool truncated)
    {
        const int width = 116, height = 512;
        const int pictureOffset = 16 + 2 * 16, pictureLength = 40 + 256 * 4 + width * height;
        var pixels = new byte[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = 253;
        for (int y = 452; y < height; y++)
            for (int x = 0; x < 9; x++) pixels[(height - 1 - y) * width + x] = 1;
        for (int y = 128; y < 136; y++)
            for (int x = 112; x < width; x++) pixels[(height - 1 - y) * width + x] = 2;
        pixels[11] = 3; // Purple touching transparent background.
        pixels[(height - 1 - 460) * width + 1] = 3; // The same color inside stone.
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            foreach (int value in new[] { 0x63727372, 3, 16, 2, 0x444e4f53, 808, 0, 0, 0x50494354, 808, pictureOffset, pictureLength })
                writer.Write(value);
            writer.Write(40);
            writer.Write(width);
            writer.Write(height);
            writer.Write((short)1);
            writer.Write((short)8);
            writer.Write(new byte[24]);
            var palette = new int[256];
            palette[1] = 0x32648c;
            palette[2] = 0xffff00;
            palette[3] = 0x800080;
            palette[253] = 0xff00ff;
            foreach (int color in palette) writer.Write(color);
            writer.Write(pixels, 0, pixels.Length - (truncated ? 1 : 0));
        }
    }
    static void CheckScaledMapFrame()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "map-frame-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(folder, "Data"), resource = Path.Combine(data, "GWorld.rsrc");
        Directory.CreateDirectory(data);
        try
        {
            Eq(WindowedMapBridge.EnsureMapFrameArt(folder) ? 1 : 0, 0, "a missing resource uses the native frame fallback");
            BridgeCall("ReleaseMapFrameArt");
            WriteMapFrameResource(resource, true);
            Eq(WindowedMapBridge.EnsureMapFrameArt(folder) ? 1 : 0, 0, "an incomplete picture uses the native frame fallback");
            BridgeCall("ReleaseMapFrameArt");
            WriteMapFrameResource(resource, false);
            Eq(WindowedMapBridge.EnsureMapFrameArt(folder) ? 1 : 0, 1, "the resource loader finds picture 808 and preserves its palette");
            IntPtr cachedArt = Field("mapFrameArtDc");
            Eq((int)GetPixel(cachedArt, 11, 511), 0xff00ff, "purple matte is cleared at the edge");
            Eq((int)GetPixel(cachedArt, 1, 460), 0x800080, "purple pixels inside artwork are preserved");
            File.Delete(resource);

            int[,] sizes = { {1280,900}, {3013,1695}, {800,600}, {3840,2089}, {3840,2160}, {1280,900} };
            for (int i = 0; i < sizes.GetLength(0); i++)
            {
                var layout = new HdLayout(sizes[i,0], sizes[i,1], 1, 1, .2, 50 + i);
                Layout(layout);
                Eq(WindowedMapBridge.EnsureMapFrameArt(folder) ? 1 : 0, 1, "resize keeps the loaded artwork without reopening the resource");
                using (Graphics terrain = Graphics.FromHdc(Field("mapDc"))) terrain.Clear(Color.DarkGreen);
                using (var frame = new Bitmap(layout.Width, layout.Height))
                using (Graphics output = Graphics.FromImage(frame))
                {
                    IntPtr dc = output.GetHdc();
                    try { WindowedMapBridge.PresentFrame(dc, true); }
                    finally { output.ReleaseHdc(dc); }
                    int left = layout.Edge(18), bottom = layout.Map.Bottom, right = layout.Map.Right - 1;
                    bool legacy = sizes[i,0] == 800;
                    Eq(frame.GetPixel(left, bottom - 1).ToArgb() & 0xffffff, legacy ? 0x006400 : 0x32648c, "left base reaches the footer at the same scale");
                    Eq(frame.GetPixel(layout.Edge(21), bottom - 1).ToArgb() & 0xffffff, 0x006400, "transparent base pixels retain terrain");
                    Eq(frame.GetPixel(right, layout.Edge(188)).ToArgb() & 0xffffff, legacy ? 0x006400 : 0xffff00, "right trim aligns with its sidebar row");
                    int ornaments = 0;
                    bool inOrnament = false;
                    for (int y = layout.Map.Top; y < bottom; y++)
                    {
                        bool isOrnament = (frame.GetPixel(right, y).ToArgb() & 0xffffff) == 0xffff00;
                        if (isOrnament && !inOrnament) ornaments++;
                        inOrnament = isOrnament;
                    }
                    Eq(ornaments, legacy ? 0 : 1, "right trim is drawn once per layout");
                    Eq(Field("mapFrameArtDc") == cachedArt ? 1 : 0, 1, "resize reuses the original frame art");
                }
            }
        }
        finally
        {
            BridgeCall("ReleaseMapFrameArt");
            File.Delete(resource);
            Directory.Delete(data);
            Directory.Delete(folder);
        }
    }
    static void CheckInstalledMapFrame(string gameDirectory)
    {
        const int water = 0x305075;
        var layout = new HdLayout(3840, 2089, 1, 1, .2, 60);
        Layout(layout);
        Eq(WindowedMapBridge.EnsureMapFrameArt(gameDirectory) ? 1 : 0, 1, "the installed GWorld resource loads through the same renderer");
        try
        {
            using (Graphics terrain = Graphics.FromHdc(Field("mapDc"))) terrain.Clear(Color.FromArgb(water | unchecked((int)0xff000000)));
            using (var frame = new Bitmap(layout.Width, layout.Height))
            using (Graphics output = Graphics.FromImage(frame))
            {
                IntPtr dc = output.GetHdc();
                try { WindowedMapBridge.PresentFrame(dc, true); }
                finally { output.ReleaseHdc(dc); }
                PixelRect map = layout.Map;
                Eq((frame.GetPixel(map.Left + layout.Edge(6), map.Bottom - 4).ToArgb() & 0xffffff) == water ? 1 : 0, 0, "installed left base extends onto the map at 4K");
                Eq((frame.GetPixel(map.Right - layout.Edge(12), map.Top + layout.Edge(8)).ToArgb() & 0xffffff) == water ? 1 : 0, 0, "installed upper right corner matches the widened frame");
                Eq((frame.GetPixel(map.Right - layout.Edge(5), map.Bottom - 5).ToArgb() & 0xffffff) == water ? 1 : 0, 0, "installed lower right corner reaches the footer at 4K");
                Eq(frame.GetPixel(map.Left + layout.Edge(42), map.Bottom - 4).ToArgb() & 0xffffff, water, "installed left base mask leaves the map visible");
            }
        }
        finally { BridgeCall("ReleaseMapFrameArt"); }
        Console.WriteLine("PASS: installed GWorld artwork, including all three reported corners at 3840x2089.");
    }
    static void CheckSidebarFirstFrame(string gameDirectory)
    {
        var layout = new HdLayout(1415, 956, 1, 1, .2, 61);
        Layout(layout);
        PixelRect filler = new PixelRect(layout.SidebarDataFoot.Left, layout.SidebarDataFoot.Bottom,
            layout.SidebarDataFoot.Right, layout.SidebarBottomBorder.Top);
        GeometryPoint button = layout.UiToPhysical(625, 345, true);
        using (var clean = new Bitmap(layout.Width, layout.Height))
        using (var selected = new Bitmap(layout.Width, layout.Height))
        {
            foreach (Bitmap target in new[] { clean, selected })
            {
                BridgeCall("ReleaseMapSkin");
                using (Graphics native = Graphics.FromHdc(Field("uiDc")))
                {
                    native.Clear(Color.FromArgb(12, 32, 42));
                    if (target == selected)
                    {
                        // The first row of fleet controls can cover the entire previous texture sample.
                        native.FillRectangle(Brushes.Orange, 609, 328, 56, 46);
                        native.FillRectangle(Brushes.Gold, 663, 331, 90, 25);
                    }
                }
                if (gameDirectory != null)
                {
                    WindowedMapBridge.CaptureMapSkin(Field("frameDc"), gameDirectory);
                    Eq((int)GetPixel(Field("skinDc"), 620, 340), 0x290800, "the filler uses the corresponding pixel from the installed map backdrop");
                }
                using (Graphics output = Graphics.FromImage(target))
                {
                    IntPtr dc = output.GetHdc();
                    try { WindowedMapBridge.PresentFrame(dc, true); }
                    finally { output.ReleaseHdc(dc); }
                }
            }
            Eq(selected.GetPixel((int)button.X, (int)button.Y).ToArgb() & 0xffffff, 0xffa500, "the original control remains visible in the live sidebar");
            var colors = new System.Collections.Generic.HashSet<int>();
            for (int y = filler.Top; y < filler.Bottom; y++)
                for (int x = filler.Left; x < filler.Right; x++)
                {
                    int pixel = clean.GetPixel(x, y).ToArgb();
                    colors.Add(pixel);
                    if (selected.GetPixel(x, y).ToArgb() != pixel) throw new Exception("First-frame fleet controls leaked into the sidebar filler.");
                }
            checks++;
            if (gameDirectory != null)
                Eq(colors.Count > 8 ? 1 : 0, 1, "the installed map backdrop provides the original fabric pattern");
        }
        BridgeCall("ReleaseMapSkin");
    }
    static void CheckSidebarBaseMolding(string gameDirectory)
    {
        const int leftMoldingColor = 0x312118, rightMoldingColor = 0xf7ded6;
        byte[] picture = gameDirectory == null ? null :
            (byte[])BridgeCall("ReadGamePicture", gameDirectory, "MapView.rsrc", 1031, 800, 600, 16);
        if (gameDirectory != null) Eq(picture == null ? 0 : 1, 1, "the pillar regression uses the shipped backdrop");

        int[,] sizes = { {800,600}, {1280,900}, {1415,956}, {3840,2160} };
        for (int i = 0; i < sizes.GetLength(0); i++)
        {
            var layout = new HdLayout(sizes[i,0], sizes[i,1], 1, 1, .2, 62 + i);
            Layout(layout);
            BridgeCall("ReleaseMapSkin");
            IntPtr ui = Field("uiDc");
            if (picture == null)
            {
                using (Graphics source = Graphics.FromHdc(ui))
                using (var leftMarker = new SolidBrush(Color.FromArgb(leftMoldingColor | unchecked((int)0xff000000))))
                using (var rightMarker = new SolidBrush(Color.FromArgb(rightMoldingColor | unchecked((int)0xff000000))))
                {
                    source.Clear(Color.FromArgb(4, 20, 35));
                    source.FillRectangle(leftMarker, 620, 530, 1, 1);
                    source.FillRectangle(rightMarker, 756, 530, 1, 1);
                }
            }
            else
            {
                Eq((bool)BridgeCall("DrawPictureRegion", ui, picture, 40, 600, new PixelRect(0, 0, 800, 600)) ? 1 : 0, 1, "the native molding is on the game UI backing");
                WindowedMapBridge.CaptureMapSkin(Field("frameDc"), gameDirectory);
            }

            using (Graphics source = Graphics.FromHdc(ui)) source.FillRectangle(Brushes.Cyan, 744, 529, 8, 4);
            using (var frame = new Bitmap(layout.Width, layout.Height))
            using (Graphics output = Graphics.FromImage(frame))
            {
                IntPtr dc = output.GetHdc();
                try { WindowedMapBridge.PresentFrame(dc, true); }
                finally { output.ReleaseHdc(dc); }
                PixelRect data = layout.SidebarDataFoot;
                int footTop = layout.SidebarFooter.Top, halfWidth = layout.Edge(4);
                int dataY = (int)layout.UiToPhysical(750, 530, true).Y;
                int footY = footTop + layout.Edge(20);
                int radius = Math.Max(1, layout.Edge(1));
                bool detached = data.Top != footTop;
                foreach (bool right in new[] { false, true })
                {
                    int start = right ? data.Right - halfWidth : data.Left;
                    int color = right ? rightMoldingColor : leftMoldingColor;
                    bool visibleAtData = false, visibleAtFoot = false;
                    for (int offset = -radius; offset <= radius; offset++)
                        for (int x = start; x < start + halfWidth; x++)
                        {
                            visibleAtData |= (frame.GetPixel(x, dataY + offset).ToArgb() & 0xffffff) == color;
                            visibleAtFoot |= (frame.GetPixel(x, footY + offset).ToArgb() & 0xffffff) == color;
                        }
                    Eq(visibleAtData ? 1 : 0, detached ? 0 : 1, "sidebar data never contains a detached molding fragment");
                    Eq(visibleAtFoot ? 1 : 0, 1, "the full pillar molding moves with its base");
                }
                GeometryPoint control = layout.UiToPhysical(748, 531, true);
                Eq(frame.GetPixel((int)control.X, (int)control.Y).ToArgb() & 0xffffff, 0x00ffff, "neighboring sidebar content keeps its original placement");
            }
        }
        BridgeCall("ReleaseMapSkin");
    }
    static void Main(string[] args)
    {
        IntPtr bmi=Marshal.AllocHGlobal(64),bits=Marshal.AllocHGlobal(16);
        try
        {
            Layout(new HdLayout(1280,900,1,1,.2,1));
            CheckMenuEdit();
            CheckPromptPlacement();
            CheckNativeBitmapCopies(bmi);
            int proxyCalls=0;
            WindowedMapBridge.MapCursorToProxy=delegate(int x,int y) {proxyCalls++;return new WindowedMapBridge.Point{X=123,Y=234};};
            var uiCursor=WindowedMapBridge.CursorToLogical(new WindowedMapBridge.Point{X=640,Y=450},false);
            Eq(uiCursor.X,400,"management polling uses fitted full-screen inverse X");
            Eq(uiCursor.Y,300,"management polling uses fitted full-screen inverse Y");
            Eq(proxyCalls,0,"hidden map cannot intercept management tracking");
            var mapCursor=WindowedMapBridge.CursorToLogical(new WindowedMapBridge.Point{X=640,Y=450},true);
            Eq(mapCursor.X,123,"visible map still uses its native proxy X");Eq(mapCursor.Y,234,"visible map still uses its native proxy Y");
            Eq(proxyCalls,1,"visible map pointer proxy called once");WindowedMapBridge.MapCursorToProxy=null;
            for(int i=0;i<64;i++) Marshal.WriteByte(bmi,i,0);
            Marshal.WriteInt32(bmi,0,40);Marshal.WriteInt32(bmi,4,2);Marshal.WriteInt32(bmi,8,2);
            Marshal.WriteInt16(bmi,12,1);Marshal.WriteInt16(bmi,14,32);
            Marshal.WriteInt32(bits,0,0xff);Marshal.WriteInt32(bits,4,0xff00);Marshal.WriteInt32(bits,8,0xff0000);Marshal.WriteInt32(bits,12,0xffffff);
            WindowedMapBridge.PresentNativeMapDib(bits,bmi,0,0,2,2,10,58);
            IntPtr dc=Field("mapDc");
            Eq((int)GetPixel(dc,10,58),0xff,"bottom-up red");Eq((int)GetPixel(dc,11,58),0xffffff,"bottom-up white");
            Eq((int)GetPixel(dc,10,59),0xff0000,"bottom-up blue");
            WindowedMapBridge.PresentNativeMapDib(bits,bmi,0,0,2,1,10,60);Eq((int)GetPixel(dc,10,60),0xff,"partial top row");
            Marshal.WriteInt32(bmi,8,-2);WindowedMapBridge.PresentNativeMapDib(bits,bmi,0,0,2,2,10,62);Eq((int)GetPixel(dc,10,62),0xff0000,"top-down blue");
            Marshal.WriteInt32(bmi,8,2);Marshal.WriteInt16(bmi,14,16);Marshal.WriteInt32(bmi,16,3);
            Marshal.WriteInt32(bmi,40,0xf800);Marshal.WriteInt32(bmi,44,0x07e0);Marshal.WriteInt32(bmi,48,0x001f);
            Marshal.WriteInt32(bits,0,0x07e0001f);Marshal.WriteInt32(bits,4,unchecked((int)0xfffff800));
            WindowedMapBridge.PresentNativeMapDib(bits,bmi,0,0,2,2,10,64);
            Eq((int)GetPixel(dc,10,64),0xff,"RGB565 masks red");Eq((int)GetPixel(dc,10,65),0xff0000,"RGB565 masks blue");
            Marshal.WriteInt32(bmi,16,0);Marshal.WriteInt32(bits,0,0x03e0001f);Marshal.WriteInt32(bits,4,0x7fff7c00);
            WindowedMapBridge.PresentNativeMapDib(bits,bmi,0,0,2,2,10,66);
            Eq((int)GetPixel(dc,10,66),0xff,"BI_RGB 16-bit RGB555 red");Eq((int)GetPixel(dc,11,66),0xffffff,"BI_RGB RGB555 white");
            int[,] sizes={{800,600},{1280,900},{1920,1080},{2560,1440},{3840,2160},{3440,1440}};
            uint steadyHandles=0;
            for(int r=0;r<sizes.GetLength(0);r++)
            foreach(double dpi in new double[]{1,1.5,2})
            foreach(double ui in new double[]{1,1.25})
            {
                HdLayout layout=new HdLayout(sizes[r,0],sizes[r,1],ui,dpi,.2,r+2);Layout(layout);
                using (Graphics g = Graphics.FromHdc(Field("uiDc")))
                {
                    g.Clear(Color.FromArgb(50, 100, 140));
                    g.FillRectangle(Brushes.Orange, 640, 400, 100, 32);
                    g.FillRectangle(Brushes.Lime, 690, 575, 4, 4);
                    g.FillRectangle(Brushes.Yellow, 690, 594, 4, 2);
                    g.FillRectangle(Brushes.Gold, 2, 34, 12, 12);
                    g.FillRectangle(Brushes.Gold, 106, 36, 8, 10);
                    g.FillRectangle(Brushes.OrangeRed, 2, 580, 12, 8);
                    g.FillRectangle(Brushes.Purple, 589, 517, 10, 11);
                    g.FillRectangle(Brushes.White, 0, 192, 10, 26);
                }
                using(Graphics g=Graphics.FromHdc(Field("mapDc"))) { g.Clear(Color.FromArgb(30,90,120));g.FillRectangle(Brushes.Red,74,122,64,64); }
                using(Bitmap output=new Bitmap(layout.Width,layout.Height,PixelFormat.Format32bppArgb))
                {
                    using(Graphics g=Graphics.FromImage(output))
                    {
                        g.Clear(Color.Magenta);IntPtr dest=g.GetHdc();
                        try { WindowedMapBridge.PresentFrame(dest,true); }
                        finally { g.ReleaseHdc(dest); }
                    }
                    BitmapData locked=output.LockBits(new Rectangle(0,0,output.Width,output.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try
                    {
                        int[] row=new int[output.Width];
                        for(int y=0;y<output.Height;y++)
                        {
                            Marshal.Copy(IntPtr.Add(locked.Scan0,y*locked.Stride),row,0,row.Length);
                            for(int x=0;x<row.Length;x++) if((row[x]&0xffffff)==0xff00ff)
                                throw new Exception("Unpainted UI/map chunk at "+x+","+y+" in "+layout);
                        }
                        checks++;
                    }
                    finally { output.UnlockBits(locked); }
                    CheckFrameTrim(output, layout);
                    int mx=layout.Map.Left,my=layout.Map.Top;
                    Eq(output.GetPixel(mx+64,my+64).ToArgb()&0xffffff,0xff0000,"map landmark starts at native offset");
                    Eq(output.GetPixel(mx+127,my+127).ToArgb()&0xffffff,0xff0000,"native 64px footprint retained");
                    Eq(output.GetPixel(mx+128,my+128).ToArgb()&0xffffff,0x1e5a78,"landmark never enlarged by UI scale");
                    Eq(output.GetPixel(layout.Sidebar.Left,0).ToArgb()&0xffffff,0x32648c,"sidebar shared edge painted");
                    Eq(output.GetPixel(0,layout.Height-1).ToArgb()&0xffffff,0x32648c,"footer filler painted");
                    GeometryPoint information=layout.UiToPhysical(692,577,true);
                    Eq(output.GetPixel((int)information.X,(int)information.Y).ToArgb()&0xffffff,0x00ff00,"last information row survives sidebar composition");
                    GeometryPoint border=layout.UiToPhysical(692,595,true);
                    Eq(output.GetPixel((int)border.X,(int)border.Y).ToArgb()&0xffffff,0xffff00,"sidebar bottom border stays at window bottom");
                    if(layout.SidebarBottomBorder.Top>layout.SidebarDataFoot.Bottom+2) {
                        int fillerY=(layout.SidebarDataFoot.Bottom+layout.SidebarBottomBorder.Top)/2;
                        Eq(output.GetPixel((int)information.X,fillerY).ToArgb()&0xffffff,0x001622,"sidebar retains a solid background without artwork");
                    }
                    IntPtr cachedBackground=Field("backgroundDc");
                    using(Graphics g=Graphics.FromHdc(Field("uiDc"))) {g.FillRectangle(Brushes.Cyan,690,575,4,4);}
                    using(Graphics g=Graphics.FromImage(output)) {
                        IntPtr dest=g.GetHdc();try {WindowedMapBridge.PresentFrame(dest,true);}finally {g.ReleaseHdc(dest);}
                    }
                    Eq(Field("backgroundDc")==cachedBackground?1:0,1,"warm presentation reuses static UI background");
                    Eq(output.GetPixel((int)information.X,(int)information.Y).ToArgb()&0xffffff,0x00ffff,"live control updates independently of cached background");
                    using(Graphics g=Graphics.FromHdc(Field("uiDc"))) {g.FillRectangle(Brushes.Lime,690,575,4,4);}
                    using(Graphics g=Graphics.FromImage(output)) {
                        IntPtr dest=g.GetHdc();try {WindowedMapBridge.PresentFrame(dest,false);}finally {g.ReleaseHdc(dest);}
                    }
                    GeometryPoint managementControl=layout.UiToPhysical(692,577,false);
                    Eq(output.GetPixel((int)managementControl.X,(int)managementControl.Y).ToArgb()&0xffffff,0x00ff00,"management bottom control remains complete after fitted scaling");
                    GeometryPoint managementBody=layout.UiToPhysical(20,20,false);
                    Eq(output.GetPixel((int)managementBody.X,(int)managementBody.Y).ToArgb()&0xffffff,0x32648c,"management page presents UI instead of map backing");
                    Eq(output.GetPixel(0,0).ToArgb()&0xffffff,layout.Menu.Left>0 || layout.Menu.Top>0 ? 0 : 0x32648c,"management margins are painted without stale map pixels");
                    var hit=WindowedMapBridge.CursorToLogical(new WindowedMapBridge.Point {X=(int)Math.Round(managementControl.X),Y=(int)Math.Round(managementControl.Y)},false);
                    if(Math.Abs(hit.X-692)>1 || Math.Abs(hit.Y-577)>1)throw new Exception("Management control polling differs from its presented position");checks++;
                }
                var physical=WindowedMapBridge.LogicalToPhysical(new WindowedMapBridge.Point{X=650,Y=580},true);
                var logical=WindowedMapBridge.PhysicalToLogical(physical,true);
                if(Math.Abs(logical.X-650)>1 || Math.Abs(logical.Y-580)>1) throw new Exception("footer hit mismatch");
                checks++;
                var ignored=WindowedMapBridge.PhysicalToLogical(new WindowedMapBridge.Point{X=layout.Map.Right-1,Y=layout.Map.Top+1},true);
                Eq(ignored.X,-1000,"UI mapping cannot alias map interior");
                uint handles=GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle,0);
                if(steadyHandles==0)steadyHandles=handles;
                if(handles>steadyHandles+2)throw new Exception("GDI handles grow across resize: "+steadyHandles+" -> "+handles);
                checks++;
            }
            CheckSinglePublish(true);
            CheckSinglePublish(false);
            CheckAnimatedMapBlits();
            CheckNativeZoomComposition();
            CheckMapWheelZoom();
            CheckSmoothMapScroll();
            CheckSidebarMouseOwnership();
            CheckScaledMapFrame();
            CheckStatusTextDoesNotRepeat(null);
            CheckSidebarFirstFrame(null);
            CheckSidebarBaseMolding(null);
            if (args.Length > 0)
            {
                CheckInstalledMapFrame(args[0]);
                CheckStatusTextDoesNotRepeat(args[0]);
                CheckSidebarFirstFrame(args[0]);
                CheckSidebarBaseMolding(args[0]);
                Console.WriteLine("PASS: first-frame fleet controls stay out of the original sidebar fabric at 1415x956.");
                Console.WriteLine("PASS: installed sidebar molding stays attached at all four tested resolutions.");
                Console.WriteLine("PASS: status text appears once with the installed backdrop at 3840x2089 and after resizing.");
            }
            CheckUiText();
            Console.WriteLine("PASS: {0} real GDI compositor/DIB/input checks, including frame trim through six successive layouts.",checks);
        }
        finally { Marshal.FreeHGlobal(bits);Marshal.FreeHGlobal(bmi); }
    }
}
