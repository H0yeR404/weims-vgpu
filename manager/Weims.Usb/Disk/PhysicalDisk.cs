// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Weims.Usb.Disk;

/// <summary>
/// A whole disk, \\.\PhysicalDriveN, as a block store: unbuffered overlapped I/O, so that nothing of the guest's
/// stays in Windows' cache; the size and sector size are the disk's own. Writes to sectors of a volume Windows has
/// mounted are refused by Windows, so the volumes are let go first (<see cref="DiskHold"/>). An error that means the
/// disk is no longer there becomes <see cref="DiskGoneException"/>, which ends the session. Needs an administrator.
/// </summary>
public sealed class PhysicalDisk : IBlockStore
{
    const FileOptions NoBuffering = (FileOptions)0x20000000;
    readonly SafeFileHandle handle;
    volatile bool gone;

    public PhysicalDisk(int number, bool readOnly)
    {
        Number = number;
        ReadOnly = readOnly;
        Path = $@"\\.\PhysicalDrive{number}";
        handle = File.OpenHandle(Path, FileMode.Open, readOnly ? FileAccess.Read : FileAccess.ReadWrite, FileShare.ReadWrite, FileOptions.Asynchronous | NoBuffering);
        try
        {
            (_, SectorSize) = DiskIo.Geometry(handle);
            // The length IOCTL gives the usable size; the geometry's may be rounded to whole cylinders on old disks.
            Length = BitConverter.ToInt64(DiskIo.Control(handle, DiskIo.DiskGetLengthInfo, null, 8, "reading the disk's length")) / SectorSize * SectorSize;
            if (SectorSize is not (512 or 4096) || Length <= 0) throw new IOException($"The disk reports {SectorSize}-byte sectors and {Length} bytes; not served.");
        }
        catch { handle.Dispose(); throw; }
    }

    public int Number { get; }
    public string Path { get; }
    public long Length { get; }
    public int SectorSize { get; }
    public bool ReadOnly { get; }
    /// <summary>Whether an I/O said the disk has gone.</summary>
    public bool Gone => gone;

    public async ValueTask Read(long offset, Memory<byte> buffer, CancellationToken token)
    {
        try
        {
            for (int done = 0; done < buffer.Length;)
            {
                int n = await RandomAccess.ReadAsync(handle, buffer[done..], offset + done, token).ConfigureAwait(false);
                if (n == 0) throw new IOException($"The disk ended at {offset + done}.");
                done += n;
            }
        }
        catch (IOException e) when (e is not DiskGoneException) { throw Translate(e, "read", offset); }
    }

    public async ValueTask Write(long offset, ReadOnlyMemory<byte> buffer, CancellationToken token)
    {
        if (ReadOnly) throw new UnauthorizedAccessException("The disk is served read-only.");
        try { await RandomAccess.WriteAsync(handle, buffer, offset, token).ConfigureAwait(false); }
        catch (IOException e) { throw Translate(e, "write", offset); }
        catch (UnauthorizedAccessException e) { throw new IOException($"write at {offset}: Windows refused it ({e.Message}); a volume on the disk is mounted.", e); }
    }

    public ValueTask Flush(CancellationToken token) => ReadOnly ? ValueTask.CompletedTask : new(Task.Run(() =>
    {
        if (!FileBlockStore.FlushFileBuffers(handle)) throw Translate(new IOException("flush", Marshal.GetHRForLastWin32Error()), "flush", 0);
    }, token));

    IOException Translate(IOException e, string what, long offset)
    {
        int error = e.HResult & 0xffff;
        if ((e.HResult & 0xffff0000) == 0x80070000 && DiskIo.Gone(error)) { gone = true; return new DiskGoneException($"{what} at {offset}: {e.Message}", e); }
        return new IOException($"{what} at {offset}: {e.Message}", e);
    }

    public void Dispose() => handle.Dispose();
}
