using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Imp2Net
{
    internal static class BuilderResourceCycle
    {
        const int BuilderEventSlot = 0x70fd14;
        const int NativeBuilderEvent = 0x40a2c7;
        const int NativeViewEvent = 0x408602;
        const int IconClick = 0x14;
        const int FirstIconId = 0x69746d41;
        const int IconCountOffset = 0xfe;
        const int IconResourceOffset = 0xb2;
        const int IconCycleOffset = 0xd8;
        const int TownResource = 28;
        const int TileSize = 40;
        const int TileCount = 108 * 60;

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void ViewEvent(IntPtr panel, int message, IntPtr source, IntPtr gameEvent);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        delegate void CenterOnTile(IntPtr view, short tile);

        static readonly ViewEvent builderEvent = OnBuilderEvent;
        static ViewEvent originalEvent, baseEvent;

        internal static void Install()
        {
            NativePatch.Require(BuilderEventSlot, BitConverter.GetBytes(NativeBuilderEvent));
            originalEvent = (ViewEvent)Marshal.GetDelegateForFunctionPointer((IntPtr)NativeBuilderEvent, typeof(ViewEvent));
            baseEvent = (ViewEvent)Marshal.GetDelegateForFunctionPointer((IntPtr)NativeViewEvent, typeof(ViewEvent));
            NativePatch.Pointer(BuilderEventSlot, builderEvent);
        }

        static void OnBuilderEvent(IntPtr panel, int message, IntPtr source, IntPtr gameEvent)
        {
            if (message == IconClick && source != IntPtr.Zero)
            {
                int icon = Marshal.ReadInt32(source, 0x1c) - FirstIconId;
                if (icon >= 0 && icon < Marshal.ReadInt16(panel, IconCountOffset))
                {
                    ShowNextTile(panel, icon);
                    baseEvent(panel, message, source, gameEvent);
                    return;
                }
            }
            originalEvent(panel, message, source, gameEvent);
        }

        static void ShowNextTile(IntPtr panel, int icon)
        {
            IntPtr map = Marshal.ReadIntPtr((IntPtr)0x7606f4);
            IntPtr viewManager = Marshal.ReadIntPtr((IntPtr)0x759888);
            if (map == IntPtr.Zero || viewManager == IntPtr.Zero) return;

            IntPtr tiles = Marshal.ReadIntPtr(map, 0x10);
            IntPtr view = Marshal.ReadIntPtr(viewManager, 0x48);
            if (tiles == IntPtr.Zero || view == IntPtr.Zero) return;

            int resource = Marshal.ReadInt16(panel, IconResourceOffset + 2 * icon);
            int indexOffset = IconCycleOffset + 2 * icon;
            int index = (ushort)Marshal.ReadInt16(panel, indexOffset);
            int nextIndex;
            int target = FindTile(map, tiles, resource, index, out nextIndex);
            if (target < 0) return;

            IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(view), 0x1e4);
            var center = (CenterOnTile)Marshal.GetDelegateForFunctionPointer(method, typeof(CenterOnTile));
            center(view, (short)target);
            Marshal.WriteInt16(panel, indexOffset, (short)nextIndex);
        }

        internal static int FindTile(IntPtr map, IntPtr tiles, int resource, int index, out int nextIndex)
        {
            var matches = new List<int>();
            for (int tileId = 0; tileId < TileCount; tileId++)
            {
                IntPtr tile = IntPtr.Add(tiles, TileSize * tileId);
                if (Marshal.ReadByte(tile, 0x11) != 0) continue; // Set by the native Builder eligibility pass.

                bool town = resource == TownResource && (Marshal.ReadByte(tile, 0x1c) & 3) == 2
                    && Marshal.ReadByte(tile, 0x15) != 0;
                if (!town && (sbyte)Marshal.ReadByte(tile, 0x14) != resource) continue;

                // Town upgrades use the province's town level. Resource tiles use the low nibble.
                int level = town ? Marshal.ReadByte(map, 0x1a + 212 * Marshal.ReadInt16(tile, 0x16))
                    : Marshal.ReadByte(tile, 0x0f) & 0x0f;
                matches.Add(level * TileCount + tileId);
            }

            nextIndex = 0;
            if (matches.Count == 0) return -1;

            matches.Sort();
            int rank = index % matches.Count;
            nextIndex = (rank + 1) % matches.Count;
            return matches[rank] % TileCount;
        }
    }
}
