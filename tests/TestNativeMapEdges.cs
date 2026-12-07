using System;
using System.IO;
using System.Runtime.InteropServices;
using Imp2Net;
using Imp2Net.Graphics;
class TestNativeMapEdges
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Classify(int x,int y,int width,int height);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address,UIntPtr length,uint type,uint protection);
    [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr address,UIntPtr length,uint protection,out uint previous);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr address,UIntPtr length,uint type);
    static int Offset(byte[] file,int address)
    {
        int pe=BitConverter.ToInt32(file,0x3c),count=BitConverter.ToUInt16(file,pe+6),section=pe+24+BitConverter.ToUInt16(file,pe+20);
        for(int i=0;i<count;i++,section+=40) {
            int rva=BitConverter.ToInt32(file,section+12),length=BitConverter.ToInt32(file,section+16);
            if(address-0x400000>=rva && address-0x400000<rva+length)
                return BitConverter.ToInt32(file,section+20)+address-0x400000-rva;
        }
        throw new Exception("Native edge instructions not found");
    }
    static void Main(string[] args)
    {
        byte[] file=File.ReadAllBytes(args[0]);int offset=Offset(file,0x4b6d30);
        byte[] expected={0x32,0xdb,0x83,0xf8,4,0x7f,4,0xb3,8,0xeb,9,0x83,0xc2,0xfc,0x3b,0xc2,0x7c,2,0xb3,4,
            0x83,0xfe,4,0x7f,5,0x80,0xcb,1,0xeb,10,0x83,0xc1,0xfc,0x3b,0xf1,0x7c,3,0x80,0xcb,2};
        for(int i=0;i<expected.Length;i++)if(file[offset+i]!=expected[i])throw new Exception("Unsupported native edge classifier");
        // Supply the original classifier's register inputs; preserve callee-save
        // registers and return its unmodified native direction-bit result.
        byte[] prefix={0x53,0x56,0x8b,0x44,0x24,12,0x8b,0x74,0x24,16,0x8b,0x54,0x24,20,0x8b,0x4c,0x24,24};
        byte[] suffix={0x0f,0xb6,0xc3,0x5e,0x5b,0xc3};
        IntPtr code=VirtualAlloc(IntPtr.Zero,(UIntPtr)4096,0x3000,4);
        if(code==IntPtr.Zero)throw new Exception("Cannot allocate edge fixture");
        try {
            Marshal.Copy(prefix,0,code,prefix.Length);
            Marshal.Copy(file,offset,IntPtr.Add(code,prefix.Length),expected.Length);
            Marshal.Copy(suffix,0,IntPtr.Add(code,prefix.Length+expected.Length),suffix.Length);
            uint previous;if(!VirtualProtect(code,(UIntPtr)4096,0x20,out previous))throw new Exception("Cannot protect edge fixture");
            Classify classify=(Classify)Marshal.GetDelegateForFunctionPointer(code,typeof(Classify));
            int checks=0;
            if(NativeMapInput.EdgeScrollMargin!=128)throw new Exception("Configured default edge margin changed");checks++;
            NativeMapInput.SetActiveMap(new IntPtr(1));
            int[,] layouts={{10,58,576,512},{18,104,1518,922},{36,208,3036,1844},{24,139,2902,1229}};
            foreach(int margin in new int[]{16,32,64,128}) {
            NativeMapInput.SetEdgeScrollMargin(margin);
            for(int layout=0;layout<layouts.GetLength(0);layout++) {
                int left=layouts[layout,0],top=layouts[layout,1],width=layouts[layout,2],height=layouts[layout,3];
                NativeMapInput.SetMapBounds(left,top,width,height);
                int[,] points={{left,top+height/2,8},{left+margin-1,top+height/2,8},{left+margin,top+height/2,0},
                    {left+width-1,top+height/2,4},{left+width/2,top,1},{left+width/2,top+height-1,2},
                    {left,top,9},{left+width-1,top+height-1,6},{left+width/2,top+height/2,0},
                    {left-1,top+height/2,-1},{left+width,top+height/2,-1},{left+width/2,top-1,-1},{left+width/2,top+height,-1}};
                foreach(int nativeWidth in new int[]{576,800,1280})
                foreach(int nativeHeight in new int[]{512,600,900})
                for(int p=0;p<points.GetLength(0);p++) {
                    NativeMapInput.Point edge=NativeMapInput.EdgeScrollPoint(points[p,0],points[p,1],nativeWidth,nativeHeight);
                    int result=edge.X<=-200 || edge.Y<=-200 ? -1 : classify(edge.X,edge.Y,nativeWidth,nativeHeight);
                    if(result!=points[p,2])throw new Exception("Native edge direction mismatch at layout "+layout+" point "+p+": "+result);
                    if (NativeMapInput.EdgeDirection(edge, nativeWidth, nativeHeight) != Math.Max(0, result))
                        throw new Exception("Edge hover sees a different direction than the game.");
                    checks++;
                }
            }
            }
            NativeMapInput.SetEdgeScrollMargin(-1);if(NativeMapInput.EdgeScrollMargin!=8)throw new Exception("Edge margin minimum missing");checks++;
            foreach(int visibleHeight in new[]{512,795,1229,1844})
            foreach(int nativeHeight in new[]{512,600,900})
            foreach(int x in new[]{0,288,575}) {
                int horizontal=x==0?8:x==575?4:0;
                var north=NativeMapInput.LimitVerticalEdge(new NativeMapInput.Point{X=x,Y=0},nativeHeight,0,visibleHeight);
                if(classify(north.X,north.Y,576,nativeHeight)!=horizontal)throw new Exception("North clamp lost horizontal corner direction");checks++;
                var south=NativeMapInput.LimitVerticalEdge(new NativeMapInput.Point{X=x,Y=nativeHeight-1},nativeHeight,((3840-visibleHeight)/64)*64,visibleHeight);
                if(classify(south.X,south.Y,576,nativeHeight)!=horizontal)throw new Exception("South clamp lost horizontal corner direction");checks++;
                var moving=NativeMapInput.LimitVerticalEdge(new NativeMapInput.Point{X=x,Y=0},nativeHeight,64,visibleHeight);
                if(classify(moving.X,moving.Y,576,nativeHeight)!=(horizontal|1))throw new Exception("Legal northward movement suppressed");checks++;
            }
            NativeMapInput.SetEdgeScrollMargin(32);
            int[,] overviewLayouts = { {800,600,10,58,586,570}, {1280,900,55,87,919,855},
                {2560,1080,578,104,1615,1026}, {1200,1100,15,187,879,955} };
            for (int i = 0; i < overviewLayouts.GetLength(0); i++)
            {
                var layout = new HdLayout(overviewLayouts[i,0], overviewLayouts[i,1], 1, 1, .2, 0);
                int left = overviewLayouts[i,2], top = overviewLayouts[i,3], right = overviewLayouts[i,4], bottom = overviewLayouts[i,5];
                int midX = (left + right) / 2, midY = (top + bottom) / 2;
                int[,] points = { {left,midY,8}, {right-32,midY,4}, {right-33,midY,0}, {midX,top,1},
                    {midX,bottom-1,2}, {right-1,bottom-1,6}, {left-1,midY,-1}, {right,midY,-1},
                    {midX,top-1,-1}, {midX,bottom,-1}, {layout.Menu.Right-1,midY,-1} };
                for (int p = 0; p < points.GetLength(0); p++)
                {
                    NativeMapInput.Point edge = NativeMapInput.EdgeScrollPoint(layout.OverviewMap, points[p,0], points[p,1], 800, 600);
                    int result = edge.X <= -200 || edge.Y <= -200 ? -1 : classify(edge.X, edge.Y, 800, 600);
                    if (result != points[p,2]) throw new Exception("Ocean overview direction mismatch at layout " + i + " point " + p);
                    checks++;
                }
            }
            NativeMapInput.SetEdgeScrollMargin(999);if(NativeMapInput.EdgeScrollMargin!=128)throw new Exception("Edge margin maximum missing");checks++;
            NativeMapInput.Clear();
            if(NativeMapInput.EdgeScrollPoint(40,200,800,600).X!=-1000)throw new Exception("Inactive map can scroll");checks++;
            var hover = new EdgeScrollDwell();
            if (hover.IsReady(4, 100) || hover.IsReady(4, 219) || !hover.IsReady(4, 220))
                throw new Exception("A right-edge hover starts only after the dwell interval.");
            if (hover.IsReady(0, 221) || hover.IsReady(4, 800) || !hover.IsReady(4, 920))
                throw new Exception("UI ownership must clear the previous edge dwell.");
            if (hover.IsReady(6, 921) || !hover.IsReady(6, 1041))
                throw new Exception("Changing to a diagonal edge must establish a new dwell.");
            checks += 8;
            Console.WriteLine("PASS: {0} HD edge-scroll checks using the original native direction instructions.",checks);
        }
        finally { VirtualFree(code,UIntPtr.Zero,0x8000); }
    }
}
