using System;
using System.Runtime.InteropServices;

namespace Bemo
{
    /// <summary>Private resident bytes by use. The heap's committed size is only
    /// used to estimate the split within its resident pages.</summary>
    public struct ProcessMemoryParts
    {
        public long DotNetHeap;
        public long HeapCommitted;
        public long CompiledCode;
        public long LibraryData;
        public long ThreadStacks;
        public int Threads;
    }

    public sealed unsafe class ProcessMemoryMap
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Page
        {
            public IntPtr Address;
            public UIntPtr Attributes;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION info, IntPtr length);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", EntryPoint = "K32QueryWorkingSetEx")]
        private static extern bool QueryWorkingSetEx(IntPtr process, Page* pages, int size);

        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_PRIVATE = 0x20000;
        private const uint MEM_IMAGE = 0x1000000;
        private const uint PAGE_GUARD = 0x100;
        private const uint ExecuteAny = 0x10 | 0x20 | 0x40 | 0x80;
        private const uint WritableAny = 0x04 | 0x08 | 0x40 | 0x80;
        private const ulong Valid = 1, Shared = 1 << 15;
        private static readonly int PageSize = Environment.SystemPageSize;
        private static readonly IntPtr InfoSize = (IntPtr)sizeof(MEMORY_BASIC_INFORMATION);

        // One buffer per open overview. Its address also identifies a large object heap segment.
        private const int BufferBytes = 96 * 1024;
        private readonly Page[] buffer = new Page[BufferBytes / sizeof(Page)];
        private static readonly byte[] older = new byte[1];

        private static IntPtr Allocation(void* address)
        {
            return VirtualQuery((IntPtr)address, out var info, InfoSize) == IntPtr.Zero
                ? IntPtr.Zero : info.AllocationBase;
        }

        // Ask for page metadata only. Reading the contents would bring pages back into RAM.
        private static long Resident(Page* pages, long start, long length)
        {
            long end = start + length;
            int resident = 0;
            while (start < end)
            {
                int count = (int)Math.Min(BufferBytes / sizeof(Page), (end - start) / PageSize);
                if (count == 0) break;
                for (int i = 0; i < count; i++, start += PageSize)
                    pages[i].Address = new IntPtr(start);
                // A range can disappear during the scan. Leave it in Other.
                if (!QueryWorkingSetEx(GetCurrentProcess(), pages, count * sizeof(Page))) continue;
                for (int i = 0; i < count; i++)
                    if ((pages[i].Attributes.ToUInt64() & (Valid | Shared)) == Valid) resident++;
            }
            return (long)resident * PageSize;
        }

        /// <summary>History needs the thread count but no page queries or working buffer.</summary>
        public static int CountThreads() => Scan(null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero).Threads;

        public ProcessMemoryParts Read()
        {
            // Pin only long enough to identify the older and newest managed heap segments.
            IntPtr oldHeap, newHeap;
            fixed (byte* oldObject = older, newObject = new byte[1])
            {
                oldHeap = Allocation(oldObject);
                newHeap = Allocation(newObject);
            }
            fixed (Page* pages = buffer)
                return Scan(pages, oldHeap, newHeap, Allocation(pages));
        }

        private static ProcessMemoryParts Scan(Page* pages, IntPtr oldHeap, IntPtr newHeap, IntPtr largeHeap)
        {
            var parts = new ProcessMemoryParts();
            IntPtr stack = IntPtr.Zero;
            long address = 0;
            while (VirtualQuery(new IntPtr(address), out var info, InfoSize) != IntPtr.Zero)
            {
                long length = info.RegionSize.ToInt64();
                long start = info.BaseAddress.ToInt64();
                if (start + length <= address) break;
                address = start + length;
                if (info.State != MEM_COMMIT) continue;

                var allocation = info.AllocationBase;
                if (info.Type == MEM_PRIVATE)
                {
                    // In ascending address order the guard precedes the stack pages in use.
                    if ((info.Protect & PAGE_GUARD) != 0 && allocation != stack)
                    {
                        stack = allocation;
                        parts.Threads++;
                    }
                    if (pages == null) continue;
                    if (allocation == stack)
                        parts.ThreadStacks += Resident(pages, start, length);
                    else if ((info.Protect & ExecuteAny) != 0)
                        parts.CompiledCode += Resident(pages, start, length);
                    else if (allocation == oldHeap || allocation == newHeap || allocation == largeHeap)
                    {
                        parts.HeapCommitted += length;
                        parts.DotNetHeap += Resident(pages, start, length);
                    }
                }
                else if (pages != null && info.Type == MEM_IMAGE && (info.Protect & WritableAny) != 0)
                    parts.LibraryData += Resident(pages, start, length);
            }
            // A 32-bit process on 64-bit Windows has two stacks per thread.
            if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess) parts.Threads /= 2;
            return parts;
        }
    }
}
