using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace YtMusic.App.Platform;

/// <summary>
/// Diagnostics only (AUDIAL_DIAGNOSTICS): one line that splits the process memory into the .NET heap, the rest of the
/// private memory (native heaps: LibVLC, WinUI/composition, images, stacks) and the mapped DLLs.
/// </summary>
internal static class MemoryProbe
{
	[StructLayout(LayoutKind.Sequential)]
	private struct MemoryBasicInformation
	{
		public IntPtr BaseAddress;
		public IntPtr AllocationBase;
		public uint AllocationProtect;
		public ushort PartitionId;
		public UIntPtr RegionSize;
		public uint State;
		public uint Protect;
		public uint Type;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct ProcessMemoryCountersEx2
	{
		public uint cb;
		public uint PageFaultCount;
		public UIntPtr PeakWorkingSetSize;
		public UIntPtr WorkingSetSize;
		public UIntPtr QuotaPeakPagedPoolUsage;
		public UIntPtr QuotaPagedPoolUsage;
		public UIntPtr QuotaPeakNonPagedPoolUsage;
		public UIntPtr QuotaNonPagedPoolUsage;
		public UIntPtr PagefileUsage;
		public UIntPtr PeakPagefileUsage;
		public UIntPtr PrivateUsage;
		public UIntPtr PrivateWorkingSetSize;
		public ulong SharedCommitUsage;
	}

	[DllImport("kernel32.dll")]
	private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation info, UIntPtr length);

	[DllImport("psapi.dll", SetLastError = true)]
	private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCountersEx2 counters, uint size);

	[StructLayout(LayoutKind.Sequential)]
	private struct HeapSummaryInfo
	{
		public uint cb;
		public UIntPtr cbAllocated;
		public UIntPtr cbCommitted;
		public UIntPtr cbReserved;
		public UIntPtr cbMaxReserve;
	}

	[DllImport("kernel32.dll")]
	private static extern uint GetProcessHeaps(uint count, IntPtr[] heaps);

	[DllImport("kernel32.dll")]
	private static extern bool HeapSummary(IntPtr heap, uint flags, ref HeapSummaryInfo summary);

	public static string Snapshot()
	{
		long priv = 0, image = 0, mapped = 0;
		var allocations = new System.Collections.Generic.Dictionary<long, long>();
		IntPtr address = IntPtr.Zero;
		uint infoSize = (uint)Marshal.SizeOf<MemoryBasicInformation>();
		while (VirtualQuery(address, out MemoryBasicInformation info, (UIntPtr)infoSize) != UIntPtr.Zero)
		{
			long size = (long)info.RegionSize.ToUInt64();
			if (info.State == 0x1000)
			{
				switch (info.Type)
				{
				case 0x20000:
					priv += size;
					allocations[info.AllocationBase.ToInt64()] = allocations.GetValueOrDefault(info.AllocationBase.ToInt64()) + size;
					break;
				case 0x40000: mapped += size; break;
				case 0x1000000: image += size; break;
				}
			}
			long next = info.BaseAddress.ToInt64() + size;
			if (next <= address.ToInt64())
			{
				break;
			}
			address = new IntPtr(next);
		}
		var counters = new ProcessMemoryCountersEx2 { cb = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
		using Process self = Process.GetCurrentProcess();
		GetProcessMemoryInfo(self.Handle, ref counters, counters.cb);
		GCMemoryInfo gc = GC.GetGCMemoryInfo(GCKind.Any);
		long gcCommitted = gc.TotalCommittedBytes;
		var gens = gc.GenerationInfo;
		int modules = 0, plugins = 0;
		try
		{
			foreach (ProcessModule module in self.Modules)
			{
				modules++;
				if (module.FileName.Contains("\\plugins\\", StringComparison.OrdinalIgnoreCase))
				{
					plugins++;
				}
				module.Dispose();
			}
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
		{
		}
		static string Mb(long bytes) => (bytes / 1048576.0).ToString("0");
		long heapCommitted = 0, heapAllocated = 0;
		IntPtr[] heaps = new IntPtr[256];
		uint heapCount = Math.Min(GetProcessHeaps(256, heaps), 256u);
		for (int i = 0; i < heapCount; i++)
		{
			var summary = new HeapSummaryInfo { cb = (uint)Marshal.SizeOf<HeapSummaryInfo>() };
			if (HeapSummary(heaps[i], 0, ref summary))
			{
				heapCommitted += (long)summary.cbCommitted.ToUInt64();
				heapAllocated += (long)summary.cbAllocated.ToUInt64();
			}
		}
		// private blocks by size: many 1-4 MB blocks are usually GPU/driver or decoded images, big ones the .NET heap
		long small = 0, mid = 0, large = 0;
		foreach (long block in allocations.Values)
		{
			if (block < 1048576) small += block; else if (block < 16777216) mid += block; else large += block;
		}
		string top = string.Join(",", allocations.Values.OrderByDescending(v => v).Take(6).Select(Mb));
		return $"privateWS={Mb((long)counters.PrivateWorkingSetSize.ToUInt64())} private={Mb((long)counters.PrivateUsage.ToUInt64())} WS={Mb((long)counters.WorkingSetSize.ToUInt64())} | gcCommitted={Mb(gcCommitted)} gcHeap={Mb(gc.HeapSizeBytes)} gen0={Mb(gens[0].SizeAfterBytes)} gen1={Mb(gens[1].SizeAfterBytes)} gen2={Mb(gens[2].SizeAfterBytes)} loh={Mb(gens[3].SizeAfterBytes)} poh={Mb(gens[4].SizeAfterBytes)} frag={Mb(gc.FragmentedBytes)} | nativePrivate={Mb(priv - gcCommitted)} heaps={Mb(heapCommitted)}/{Mb(heapAllocated)}x{heapCount} blocks<1M={Mb(small)} 1-16M={Mb(mid)} >16M={Mb(large)} top=[{top}] imageCommit={Mb(image)} mapped={Mb(mapped)} | modules={modules} vlcPlugins={plugins} threads={self.Threads.Count} handles={self.HandleCount}";
	}
}
