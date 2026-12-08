using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace MultiPresenceProfiles.Common;

public struct SectionInfo
{
	public string Name;
	public ulong VirtualAddress;
	public uint VirtualSize;
}

public static class Wow64MemoryHelper
{
	[DllImport("kernel32.dll", SetLastError = true)]
	public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool CloseHandle(IntPtr hObject);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWow64Process(IntPtr hProcess, out bool wow64Process);

	[DllImport("kernel32.dll", SetLastError = true)]
	public static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, [Out] byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

	[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern UIntPtr VirtualQueryEx(IntPtr hProcess, IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, UIntPtr dwLength);

	[StructLayout(LayoutKind.Sequential)]
	private struct MEMORY_BASIC_INFORMATION
	{
		public IntPtr BaseAddress;
		public IntPtr AllocationBase;
		public uint AllocationProtect;
		public UIntPtr RegionSize;
		public uint State;
		public uint Protect;
		public uint Type;
	}

	private const uint MEM_COMMIT = 0x1000;
	private const uint PAGE_NOACCESS = 0x01;
	private const uint PAGE_GUARD = 0x100;
	private const uint PAGE_READABLE_MASK = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;

	[DllImport("ntdll.dll", SetLastError = true)]
	public static extern int NtWow64QueryInformationProcess64(
		IntPtr ProcessHandle,
		int ProcessInformationClass,
		ref PROCESS_BASIC_INFORMATION64 ProcessInformation,
		int ProcessInformationLength,
		out int ReturnLength);

	[DllImport("ntdll.dll", SetLastError = true)]
	public static extern int NtWow64ReadVirtualMemory64(
		IntPtr ProcessHandle,
		ulong BaseAddress,
		[Out] byte[] Buffer,
		ulong BufferLength,
		out ulong ReturnLength);

	[StructLayout(LayoutKind.Sequential)]
	public struct PROCESS_BASIC_INFORMATION64
	{
		public ulong ExitStatus;
		public ulong PebBaseAddress;
		public ulong AffinityMask;
		public ulong BasePriority;
		public ulong UniqueProcessId;
		public ulong InheritedFromUniqueProcessId;
	}

	public static bool IsProcess64Bit(IntPtr hProcess)
	{
		if (!Environment.Is64BitOperatingSystem)
		{
			return false;
		}

		if (IsWow64Process(hProcess, out bool isWow64))
		{
			return !isWow64;
		}

		return false;
	}

	public static bool Get64BitModuleInfo(IntPtr hProcess, out ulong imageBase, out int imageSize, out List<SectionInfo> sections)
	{
		imageBase = 0;
		imageSize = 0;
		sections = new List<SectionInfo>();

		try
		{
			PROCESS_BASIC_INFORMATION64 pbi = new PROCESS_BASIC_INFORMATION64();
			int retLen;
			int status = NtWow64QueryInformationProcess64(hProcess, 0, ref pbi, Marshal.SizeOf(typeof(PROCESS_BASIC_INFORMATION64)), out retLen);
			if (status != 0 || pbi.PebBaseAddress == 0)
			{
				return false;
			}

			byte[] pebBuf = new byte[32];
			ulong readLen;
			int rPeb = NtWow64ReadVirtualMemory64(hProcess, pbi.PebBaseAddress, pebBuf, (ulong)pebBuf.Length, out readLen);
			if (rPeb != 0 || readLen < 24)
			{
				return false;
			}

			imageBase = BitConverter.ToUInt64(pebBuf, 0x10);
			if (imageBase == 0)
			{
				return false;
			}

			Parse64BitSections(hProcess, imageBase, out imageSize, sections);
			return true;
		}
		catch
		{
			return false;
		}
	}

	public static bool Get64BitModuleByName(IntPtr hProcess, string targetModuleName, out ulong imageBase, out int imageSize, out List<SectionInfo> sections)
	{
		imageBase = 0;
		imageSize = 0;
		sections = new List<SectionInfo>();
		if (string.IsNullOrWhiteSpace(targetModuleName))
		{
			return false;
		}

		try
		{
			PROCESS_BASIC_INFORMATION64 pbi = new PROCESS_BASIC_INFORMATION64();
			int retLen;
			if (NtWow64QueryInformationProcess64(hProcess, 0, ref pbi, Marshal.SizeOf(typeof(PROCESS_BASIC_INFORMATION64)), out retLen) != 0 || pbi.PebBaseAddress == 0)
			{
				return false;
			}

			byte[] pebBuf = new byte[32];
			ulong readLen;
			if (NtWow64ReadVirtualMemory64(hProcess, pbi.PebBaseAddress, pebBuf, (ulong)pebBuf.Length, out readLen) != 0 || readLen < 24)
			{
				return false;
			}

			ulong ldr = BitConverter.ToUInt64(pebBuf, 0x18);
			if (ldr == 0)
			{
				return false;
			}

			byte[] ldrBuf = new byte[32];
			if (NtWow64ReadVirtualMemory64(hProcess, ldr + 0x10, ldrBuf, 16, out readLen) != 0 || readLen < 16)
			{
				return false;
			}

			ulong listHead = ldr + 0x10;
			ulong cur = BitConverter.ToUInt64(ldrBuf, 0);
			byte[] entryBuf = new byte[0x70];
			for (int i = 0; i < 256 && cur != 0 && cur != listHead; i++)
			{
				if (NtWow64ReadVirtualMemory64(hProcess, cur, entryBuf, (ulong)entryBuf.Length, out readLen) != 0 || readLen < 0x68)
				{
					break;
				}

				ulong next = BitConverter.ToUInt64(entryBuf, 0);
				ulong dllBase = BitConverter.ToUInt64(entryBuf, 0x30);
				ushort nameLen = BitConverter.ToUInt16(entryBuf, 0x58);
				ulong namePtr = BitConverter.ToUInt64(entryBuf, 0x60);

				if (dllBase != 0 && nameLen > 0 && nameLen <= 512 && namePtr != 0)
				{
					byte[] nameBytes = new byte[nameLen];
					if (NtWow64ReadVirtualMemory64(hProcess, namePtr, nameBytes, (ulong)nameBytes.Length, out readLen) == 0 && readLen == (ulong)nameBytes.Length)
					{
						string baseName = Encoding.Unicode.GetString(nameBytes);
						if (string.Equals(baseName, targetModuleName, StringComparison.OrdinalIgnoreCase))
						{
							imageBase = dllBase;
							Parse64BitSections(hProcess, imageBase, out imageSize, sections);
							return true;
						}
					}
				}

				cur = next;
			}
		}
		catch
		{
		}

		return false;
	}

	public static bool Get64BitLargestModule(
		IntPtr hProcess,
		int minSizeBytes,
		out ulong imageBase,
		out int imageSize,
		out string moduleName,
		out List<SectionInfo> sections)
	{
		imageBase = 0;
		imageSize = 0;
		moduleName = null;
		sections = new List<SectionInfo>();

		try
		{
			PROCESS_BASIC_INFORMATION64 pbi = new PROCESS_BASIC_INFORMATION64();
			int retLen;
			if (NtWow64QueryInformationProcess64(hProcess, 0, ref pbi, Marshal.SizeOf(typeof(PROCESS_BASIC_INFORMATION64)), out retLen) != 0 || pbi.PebBaseAddress == 0)
			{
				return false;
			}

			byte[] pebBuf = new byte[32];
			ulong readLen;
			if (NtWow64ReadVirtualMemory64(hProcess, pbi.PebBaseAddress, pebBuf, (ulong)pebBuf.Length, out readLen) != 0 || readLen < 24)
			{
				return false;
			}

			ulong ldr = BitConverter.ToUInt64(pebBuf, 0x18);
			if (ldr == 0)
			{
				return false;
			}

			byte[] ldrBuf = new byte[32];
			if (NtWow64ReadVirtualMemory64(hProcess, ldr + 0x10, ldrBuf, 16, out readLen) != 0 || readLen < 16)
			{
				return false;
			}

			ulong listHead = ldr + 0x10;
			ulong cur = BitConverter.ToUInt64(ldrBuf, 0);
			byte[] entryBuf = new byte[0x70];
			ulong bestBase = 0;
			int bestSize = 0;
			string bestName = null;

			for (int i = 0; i < 512 && cur != 0 && cur != listHead; i++)
			{
				if (NtWow64ReadVirtualMemory64(hProcess, cur, entryBuf, (ulong)entryBuf.Length, out readLen) != 0 || readLen < 0x68)
				{
					break;
				}

				ulong next = BitConverter.ToUInt64(entryBuf, 0);
				ulong dllBase = BitConverter.ToUInt64(entryBuf, 0x30);
				uint sizeOfImage = BitConverter.ToUInt32(entryBuf, 0x40);
				ushort nameLen = BitConverter.ToUInt16(entryBuf, 0x58);
				ulong namePtr = BitConverter.ToUInt64(entryBuf, 0x60);

				if (dllBase != 0 && sizeOfImage >= (uint)minSizeBytes && sizeOfImage <= 0x40000000u && (int)sizeOfImage > bestSize)
				{
					bestBase = dllBase;
					bestSize = (int)sizeOfImage;
					bestName = null;
					if (nameLen > 0 && nameLen <= 512 && namePtr != 0)
					{
						byte[] nameBytes = new byte[nameLen];
						if (NtWow64ReadVirtualMemory64(hProcess, namePtr, nameBytes, (ulong)nameBytes.Length, out readLen) == 0 && readLen == (ulong)nameBytes.Length)
						{
							bestName = Encoding.Unicode.GetString(nameBytes);
						}
					}
				}

				cur = next;
			}

			if (bestBase != 0)
			{
				imageBase = bestBase;
				moduleName = bestName;
				Parse64BitSections(hProcess, imageBase, out imageSize, sections);
				if (imageSize < bestSize)
				{
					imageSize = bestSize;
				}
				return true;
			}
		}
		catch
		{
		}

		return false;
	}

	private static void Parse64BitSections(IntPtr hProcess, ulong imageBase, out int imageSize, List<SectionInfo> sections)
	{
		imageSize = 0;
		byte[] peBuf = new byte[0x1000];
		ulong readLen;
		if (NtWow64ReadVirtualMemory64(hProcess, imageBase, peBuf, (ulong)peBuf.Length, out readLen) == 0 && readLen >= 0x40)
		{
			uint e_lfanew = BitConverter.ToUInt32(peBuf, 0x3C);
			if (e_lfanew > 0 && e_lfanew < 0x800 && e_lfanew + 0x100 <= peBuf.Length)
			{
				uint sizeOfImage = BitConverter.ToUInt32(peBuf, (int)(e_lfanew + 0x18 + 0x38));
				imageSize = (int)sizeOfImage;

				ushort numberOfSections = BitConverter.ToUInt16(peBuf, (int)(e_lfanew + 4 + 2));
				ushort sizeOfOptionalHeader = BitConverter.ToUInt16(peBuf, (int)(e_lfanew + 4 + 16));
				int sectionTableOffset = (int)(e_lfanew + 4 + 20 + sizeOfOptionalHeader);

				for (int i = 0; i < numberOfSections; i++)
				{
					int secOff = sectionTableOffset + (i * 40);
					if (secOff + 40 <= peBuf.Length)
					{
						string secName = Encoding.ASCII.GetString(peBuf, secOff, 8).TrimEnd('\0');
						uint virtualSize = BitConverter.ToUInt32(peBuf, secOff + 8);
						uint virtualAddress = BitConverter.ToUInt32(peBuf, secOff + 12);
						sections.Add(new SectionInfo
						{
							Name = secName,
							VirtualAddress = imageBase + virtualAddress,
							VirtualSize = virtualSize
						});
					}
				}
			}
		}

		if (imageSize <= 0)
		{
			imageSize = 256 * 1024 * 1024;
		}
	}

	public static string GetProcessImagePath(IntPtr hProcess)
	{
		if (hProcess == IntPtr.Zero)
		{
			return null;
		}

		try
		{
			uint capacity = 1024;
			var sb = new StringBuilder((int)capacity);
			if (QueryFullProcessImageNameW(hProcess, 0, sb, ref capacity) && capacity > 0)
			{
				return sb.ToString();
			}
		}
		catch
		{
		}

		return null;
	}

	public static bool TryValidate64BitPeImage(
		IntPtr hProcess,
		bool is64BitTarget,
		ulong candidateBase,
		int minSizeBytes,
		out int imageSize,
		out List<SectionInfo> sections)
	{
		imageSize = 0;
		sections = new List<SectionInfo>();

		if (hProcess == IntPtr.Zero || candidateBase < 0x10000)
		{
			return false;
		}

		byte[] peBuf = new byte[0x1000];
		if (!ReadMemory(hProcess, is64BitTarget, candidateBase, peBuf, peBuf.Length, out int bytesRead) || bytesRead < 0x100)
		{
			return false;
		}

		if (peBuf[0] != 0x4D || peBuf[1] != 0x5A)
		{
			return false;
		}

		uint eLfanew = BitConverter.ToUInt32(peBuf, 0x3C);
		if (eLfanew < 0x40 || eLfanew >= 0x800 || eLfanew + 0x100 > (uint)peBuf.Length)
		{
			return false;
		}

		if (BitConverter.ToUInt32(peBuf, (int)eLfanew) != 0x00004550u)
		{
			return false;
		}

		ushort machine = BitConverter.ToUInt16(peBuf, (int)(eLfanew + 4));
		if (machine != 0x8664)
		{
			return false;
		}

		ushort optMagic = BitConverter.ToUInt16(peBuf, (int)(eLfanew + 24));
		if (optMagic != 0x020B)
		{
			return false;
		}

		uint sizeOfImage = BitConverter.ToUInt32(peBuf, (int)(eLfanew + 24 + 56));
		if (sizeOfImage < (uint)minSizeBytes || sizeOfImage > 0x40000000u)
		{
			return false;
		}

		ushort numberOfSections = BitConverter.ToUInt16(peBuf, (int)(eLfanew + 6));
		ushort sizeOfOptionalHeader = BitConverter.ToUInt16(peBuf, (int)(eLfanew + 20));
		int sectionTableOffset = (int)(eLfanew + 24 + sizeOfOptionalHeader);
		if (numberOfSections == 0 || numberOfSections > 96 || sectionTableOffset + (numberOfSections * 40) > peBuf.Length)
		{
			return false;
		}

		for (int i = 0; i < numberOfSections; i++)
		{
			int secOff = sectionTableOffset + (i * 40);
			string secName = Encoding.ASCII.GetString(peBuf, secOff, 8).TrimEnd('\0');
			uint virtualSize = BitConverter.ToUInt32(peBuf, secOff + 8);
			uint virtualAddress = BitConverter.ToUInt32(peBuf, secOff + 12);
			sections.Add(new SectionInfo
			{
				Name = secName,
				VirtualAddress = candidateBase + virtualAddress,
				VirtualSize = virtualSize
			});
		}

		imageSize = (int)sizeOfImage;
		return true;
	}

	public static bool Find64BitMappedPeImage(
		IntPtr hProcess,
		bool is64BitTarget,
		int minSizeBytes,
		ulong[] preferredBases,
		out ulong imageBase,
		out int imageSize,
		out List<SectionInfo> sections)
	{
		imageBase = 0;
		imageSize = 0;
		sections = new List<SectionInfo>();

		if (preferredBases != null)
		{
			for (int i = 0; i < preferredBases.Length; i++)
			{
				if (TryValidate64BitPeImage(hProcess, is64BitTarget, preferredBases[i], minSizeBytes, out imageSize, out sections))
				{
					imageBase = preferredBases[i];
					return true;
				}
			}
		}

		if (IntPtr.Size != 8)
		{
			return false;
		}

		ulong addr = 0x10000;
		UIntPtr mbiSize = (UIntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION));
		ulong bestBase = 0;
		int bestSize = 0;
		List<SectionInfo> bestSections = null;

		while (addr < 0x00007FFFFFFFFFFFUL)
		{
			if (VirtualQueryEx(hProcess, (IntPtr)(long)addr, out MEMORY_BASIC_INFORMATION mbi, mbiSize) == UIntPtr.Zero)
			{
				break;
			}

			ulong baseAddr = (ulong)mbi.BaseAddress.ToInt64();
			ulong regionSize = mbi.RegionSize.ToUInt64();
			if (regionSize == 0)
			{
				break;
			}

			if (mbi.State == MEM_COMMIT
				&& (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0
				&& (mbi.Protect & PAGE_READABLE_MASK) != 0
				&& baseAddr == (ulong)mbi.AllocationBase.ToInt64())
			{
				if (TryValidate64BitPeImage(hProcess, is64BitTarget, baseAddr, minSizeBytes, out int foundSize, out List<SectionInfo> foundSections)
					&& foundSize > bestSize)
				{
					bestBase = baseAddr;
					bestSize = foundSize;
					bestSections = foundSections;
				}
			}

			ulong next = baseAddr + regionSize;
			if (next <= addr)
			{
				break;
			}
			addr = next;
		}

		if (bestBase != 0)
		{
			imageBase = bestBase;
			imageSize = bestSize;
			sections = bestSections;
			return true;
		}

		return false;
	}

	public static bool ReadMemory(IntPtr hProcess, bool is64BitTarget, ulong address, byte[] buffer, int length, out int bytesRead)
	{
		bytesRead = 0;
		if (length <= 0)
		{
			return true;
		}

		if (is64BitTarget && IntPtr.Size == 4)
		{
			ulong read;
			int status = NtWow64ReadVirtualMemory64(hProcess, address, buffer, (ulong)length, out read);
			bytesRead = (int)read;
			return status == 0 && bytesRead == length;
		}
		else
		{
			return ReadProcessMemory(hProcess, (IntPtr)(long)address, buffer, length, out bytesRead) && bytesRead == length;
		}
	}
}
