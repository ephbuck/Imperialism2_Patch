using System;
using System.Runtime.InteropServices;
using Imp2Net;

static class TestBuilderResourceCycle
{
    const int TileSize = 40;
    const int TileCount = 108 * 60;

    static void Main()
    {
        byte[] data = new byte[TileCount * TileSize];
        for (int tile = 0; tile < TileCount; tile++) data[tile * TileSize + 0x11] = 1;
        SetResource(data, 94, 5, 2);
        SetResource(data, 105, 5, 1);
        SetResource(data, 410, 5, 0xb0); // Upper nibble is not part of development.
        SetResource(data, 830, 5, 0);
        SetResource(data, 6479, 7, 0);
        SetResource(data, 1, 5, 0);
        data[TileSize + 0x11] = 1;

        SetTown(data, 9, 2, 2);
        SetTown(data, 320, 0, 2);
        SetTown(data, 502, 1, 2);
        SetTown(data, 3, 0, 1); // Capital flag.
        SetTown(data, 4, 0, 2);
        data[4 * TileSize + 0x15] = 0;

        byte[] mapData = new byte[0x1b + 212 * 2];
        mapData[0x1a] = 1;
        mapData[0x1a + 212] = 1;
        mapData[0x1a + 212 * 2] = 3;
        IntPtr tiles = Marshal.AllocHGlobal(data.Length);
        IntPtr map = Marshal.AllocHGlobal(mapData.Length);
        try
        {
            Marshal.Copy(data, 0, tiles, data.Length);
            Marshal.Copy(mapData, 0, map, mapData.Length);
            Check(map, tiles, 5, 0, 410, 1);
            Check(map, tiles, 7, 0, 6479, 0);
            Check(map, tiles, 5, 1, 830, 2);
            Check(map, tiles, 5, 2, 105, 3);
            Check(map, tiles, 5, 3, 94, 0);
            Check(map, tiles, 5, 0, 410, 1);
            Check(map, tiles, 0, 0, -1, 0);
            Check(map, tiles, 28, 0, 320, 1);
            Check(map, tiles, 28, 1, 502, 2);
            Check(map, tiles, 28, 2, 9, 0);
            Marshal.WriteByte(tiles, 410 * TileSize + 0x11, 1);
            Check(map, tiles, 5, 3, 830, 1); // Wrap against the live count.
            Marshal.WriteByte(tiles, 830 * TileSize + 0x0f, 3);
            Check(map, tiles, 5, 0, 105, 1); // Pick up a new development level.
        }
        finally
        {
            Marshal.FreeHGlobal(map);
            Marshal.FreeHGlobal(tiles);
        }
        Console.WriteLine("PASS: Builder resource and town ordering, eligibility, wraparound, and live tile changes.");
    }

    static void SetResource(byte[] data, int tile, byte resource, byte development)
    {
        int offset = tile * TileSize;
        data[offset + 0x0f] = development;
        data[offset + 0x11] = 0;
        data[offset + 0x14] = resource;
    }

    static void SetTown(byte[] data, int tile, byte province, byte flags)
    {
        SetResource(data, tile, 0xff, 0);
        int offset = tile * TileSize;
        data[offset + 0x15] = 1;
        data[offset + 0x16] = province;
        data[offset + 0x1c] = flags;
    }

    static void Check(IntPtr map, IntPtr tiles, int resource, int index, int expectedTile, int expectedNext)
    {
        int next;
        int tile = BuilderResourceCycle.FindTile(map, tiles, resource, index, out next);
        if (tile != expectedTile || next != expectedNext)
            throw new InvalidOperationException(string.Format("Resource {0}, index {1}: got tile {2} and next index {3}, expected {4} and {5}.",
                resource, index, tile, next, expectedTile, expectedNext));
    }
}
