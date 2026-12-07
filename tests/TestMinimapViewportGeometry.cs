using System;
using Imp2Net.Graphics;
class TestMinimapViewportGeometry
{
    static int checks;
    static void Check(bool condition,string name) { if(!condition)throw new Exception(name);checks++; }
    static void Main()
    {
        PixelRect original=MinimapViewportGeometry.Calculate(4160,1344,576,512,30,2);
        Check(original.Width==18 && original.Height==16,"original viewport uses actual map coverage");
        Check(original.Left==70 && original.Top==38,"marker aligns camera with minimap bitmap origin");
        PixelRect hd=MinimapViewportGeometry.Calculate(4160,1344,1012,795,33,12);
        Check(hd.Width==32 && hd.Height==25,"HD marker uses independent fractional tile spans");
        Check(hd.Left==64 && hd.Top==18,"HD camera origin stays aligned");
        PixelRect zoomed = MinimapViewportGeometry.Calculate(4160, 1344,
            MapZoomGeometry.NativeExtent(1013, MapZoomGeometry.Maximum),
            MapZoomGeometry.NativeExtent(797, MapZoomGeometry.Maximum), 33, 12);
        Check(zoomed.Width == 16 && zoomed.Height == 12, "2x minimap marker covers the smaller native viewport");
        Check(zoomed.Left == hd.Left && zoomed.Top == hd.Top, "zoomed marker retains the native camera origin");
        PixelRect wrap=MinimapViewportGeometry.Calculate(0,0,1012,795,100,0);
        Check(wrap.Left==16 && wrap.Top==0,"horizontal seam and north limit");
        Check(MinimapViewportGeometry.Calculate(6912,0,1012,795,100,0).Left==wrap.Left,"equivalent wrapped camera");
        int[,] resolutions={{800,600},{1280,900},{1920,1080},{2560,1440},{3840,2160},{3440,1440},{1200,1800}};
        for(int i=0;i<resolutions.GetLength(0);i++)
        foreach(double dpi in new double[]{1,1.5,2})
        foreach(double scale in new double[]{.75,1,1.25}) {
            HdLayout layout=new HdLayout(resolutions[i,0],resolutions[i,1],scale,dpi,.2,i);
            int w=layout.Map.Width,h=layout.Map.Height;
            PixelRect marker=MinimapViewportGeometry.Calculate(4160,1344,w,h,30,2);
            Check(Math.Abs(marker.Width-w/32.0)<=.5,"marker horizontal coverage rounds to one minimap pixel");
            Check(Math.Abs(marker.Height-h/32.0)<=.5,"marker vertical coverage rounds to one minimap pixel");
            PixelRect wider=MinimapViewportGeometry.Calculate(4160,1344,w+320,h,30,2);
            Check(wider.Width==marker.Width+10 && wider.Height==marker.Height,"width changes without changing height");
            PixelRect taller=MinimapViewportGeometry.Calculate(4160,1344,w,h+320,30,2);
            Check(taller.Width==marker.Width && taller.Height==marker.Height+10,"height changes without changing width");
            Check(marker.Left==wider.Left && marker.Top==taller.Top,"size does not change camera origin");
        }
        Console.WriteLine("PASS: {0} minimap viewport checks; independent width/height, camera alignment, wrapping, DPI and portrait/ultrawide layouts.",checks);
    }
}
