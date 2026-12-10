// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Weims.Usb.Disk;

/// <summary>
/// The blocks of a disk as the NBD server serves them. Every offset and length the server passes is a whole number
/// of sectors and lies inside the disk; the server checks that before it calls. Buffers are aligned to 4096 bytes,
/// as unbuffered I/O on a physical disk needs.
/// </summary>
public interface IBlockStore : IDisposable
{
    /// <summary>The size in bytes, a whole number of sectors.</summary>
    long Length { get; }
    /// <summary>The smallest unit the store reads and writes: 512 or 4096.</summary>
    int SectorSize { get; }
    bool ReadOnly { get; }
    ValueTask Read(long offset, Memory<byte> buffer, CancellationToken token);
    ValueTask Write(long offset, ReadOnlyMemory<byte> buffer, CancellationToken token);
    /// <summary>Returns once everything written before is on the medium.</summary>
    ValueTask Flush(CancellationToken token);
}

/// <summary>The disk behind a store is no longer there (unplugged, its medium taken out): the session ends.</summary>
public sealed class DiskGoneException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>A file as a disk: an image file, and the stand-in for a physical disk in tests.</summary>
public sealed partial class FileBlockStore : IBlockStore
{
    readonly SafeFileHandle handle;

    /// <param name="sectorSize">The sector size reported to the client; the file's length is rounded down to whole sectors.</param>
    public FileBlockStore(string path, bool readOnly, int sectorSize = 512)
    {
        if (sectorSize is not (512 or 4096)) throw new ArgumentOutOfRangeException(nameof(sectorSize), "The sector size must be 512 or 4096.");
        handle = File.OpenHandle(path, FileMode.Open, readOnly ? FileAccess.Read : FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous);
        SectorSize = sectorSize;
        ReadOnly = readOnly;
        Length = RandomAccess.GetLength(handle) / sectorSize * sectorSize;
    }

    public long Length { get; }
    public int SectorSize { get; }
    public bool ReadOnly { get; }

    public async ValueTask Read(long offset, Memory<byte> buffer, CancellationToken token)
    {
        for (int done = 0; done < buffer.Length;)
        {
            int n = await RandomAccess.ReadAsync(handle, buffer[done..], offset + done, token).ConfigureAwait(false);
            if (n == 0) { buffer.Span[done..].Clear(); return; }
            done += n;
        }
    }

    public ValueTask Write(long offset, ReadOnlyMemory<byte> buffer, CancellationToken token) =>
        ReadOnly ? throw new UnauthorizedAccessException("The store is read-only.") : RandomAccess.WriteAsync(handle, buffer, offset, token);

    public ValueTask Flush(CancellationToken token) =>
        ReadOnly ? ValueTask.CompletedTask : new(Task.Run(() => { if (!FlushFileBuffers(handle)) throw new IOException("FlushFileBuffers failed: " + Marshal.GetLastPInvokeError()); }, token));

    public void Dispose() => handle.Dispose();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FlushFileBuffers(SafeFileHandle file);
}

/// <summary>Native memory aligned for unbuffered I/O, freed when disposed.</summary>
public sealed unsafe class AlignedBuffer : MemoryManager<byte>
{
    public const int Alignment = 4096;
    byte* pointer;
    readonly int length;

    public AlignedBuffer(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        this.length = length;
        pointer = (byte*)NativeMemory.AlignedAlloc((nuint)Math.Max(length, 1), Alignment);
    }

    public override Span<byte> GetSpan() => pointer == null ? throw new ObjectDisposedException(nameof(AlignedBuffer)) : new(pointer, length);
    public override MemoryHandle Pin(int elementIndex = 0) => new(pointer + elementIndex);
    public override void Unpin() { }
    public void Dispose() => ((IDisposable)this).Dispose();

    protected override void Dispose(bool disposing)
    {
        if (pointer == null) return;
        NativeMemory.AlignedFree(pointer);
        pointer = null;
    }
}
