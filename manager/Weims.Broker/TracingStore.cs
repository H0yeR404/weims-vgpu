// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using SMBLibrary;
using SmbAttributes = SMBLibrary.FileAttributes;

namespace Weims.Broker;

/// <summary>
/// Writes every call the SMB library makes to a share's file store into the log: what was asked, of which
/// open file, and what was answered. In use only with WEIMS_SMB_TRACE=1. The library's own log names the
/// first request of a chain and the requests that failed; a client such as Finder also gives up over answers
/// the library does not log, so this names each read, write and change of attributes with its result.
/// </summary>
public sealed class TracingStore(INTFileStore inner, string share, Action<string> log) : INTFileStore
{
    // A handle of the library's Windows store is a boxed IntPtr, which compares by value.
    readonly ConcurrentDictionary<object, string> open = new();
    int opened;

    string Name(object? handle) => handle != null && open.TryGetValue(handle, out var name) ? name : "#?";
    static string Printable(string? text) => new((text ?? "").Where(c => !char.IsControl(c)).Take(300).ToArray());
    static string Time(SetFileTime time) => time.MustNotChange ? "keep" : time.Time is { } value ? value.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") : "-";
    void Say(string what, NTStatus status, Stopwatch watch, string? more = null)
        => log($"smb store \"{share}\" {what} -> {status}{(string.IsNullOrEmpty(more) ? "" : ", " + more)} ({watch.Elapsed.TotalMilliseconds:0.0} ms)");

    static string Describe(FileInformation? information) => information switch
    {
        FileStreamInformation streams => "streams: " + (streams.Entries.Count == 0 ? "none" : string.Join(" ", streams.Entries.Select(e => $"{Printable(e.StreamName)}={e.StreamSize}"))),
        FileNetworkOpenInformation network => $"size={network.EndOfFile} attributes={network.FileAttributes}",
        FileAllInformation all => $"size={all.StandardInformation.EndOfFile} attributes={all.BasicInformation.FileAttributes} directory={all.StandardInformation.Directory}",
        FileStandardInformation standard => $"size={standard.EndOfFile} delete={standard.DeletePending}",
        FileBasicInformation basic => $"created={Time(basic.CreationTime)} written={Time(basic.LastWriteTime)} accessed={Time(basic.LastAccessTime)} changed={Time(basic.ChangeTime)} attributes={basic.FileAttributes}",
        FileEndOfFileInformation end => $"size={end.EndOfFile}",
        FileAllocationInformation allocation => $"allocation={allocation.AllocationSize}",
        FileRenameInformationType2 rename => $"to \"{Printable(rename.FileName)}\" replace={rename.ReplaceIfExists}",
        FileDispositionInformation disposition => $"delete={disposition.DeletePending}",
        _ => ""
    };

    public NTStatus CreateFile(out object handle, out FileStatus fileStatus, string path, AccessMask desiredAccess, SmbAttributes fileAttributes, ShareAccess shareAccess, CreateDisposition createDisposition, CreateOptions createOptions, SecurityContext securityContext)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.CreateFile(out handle, out fileStatus, path, desiredAccess, fileAttributes, shareAccess, createDisposition, createOptions, securityContext);
        string? result = null;
        if (status == NTStatus.STATUS_SUCCESS && handle != null)
        {
            string name = $"#{Interlocked.Increment(ref opened)} \"{Printable(path)}\"";
            open[handle] = name; result = $"{fileStatus} as {name}";
        }
        Say($"create \"{Printable(path)}\" access=0x{(uint)desiredAccess:x8} share={shareAccess} disposition={createDisposition} options={createOptions} attributes={fileAttributes}", status, watch, result);
        return status;
    }

    public NTStatus CloseFile(object handle)
    {
        var watch = Stopwatch.StartNew(); string name = Name(handle);
        var status = inner.CloseFile(handle);
        if (handle != null) open.TryRemove(handle, out _);
        Say($"{name}: close", status, watch);
        return status;
    }

    public NTStatus ReadFile(out byte[] data, object handle, long offset, int maxCount)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.ReadFile(out data, handle, offset, maxCount);
        Say($"{Name(handle)}: read {maxCount} at {offset}", status, watch, status == NTStatus.STATUS_SUCCESS ? $"{data?.Length ?? 0} read" : null);
        return status;
    }

    public NTStatus WriteFile(out int numberOfBytesWritten, object handle, long offset, byte[] data)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.WriteFile(out numberOfBytesWritten, handle, offset, data);
        Say($"{Name(handle)}: write {data.Length} at {offset}", status, watch, $"{numberOfBytesWritten} written");
        return status;
    }

    public NTStatus FlushFileBuffers(object handle)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.FlushFileBuffers(handle);
        Say($"{Name(handle)}: flush", status, watch);
        return status;
    }

    public NTStatus LockFile(object handle, long byteOffset, long length, bool exclusiveLock)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.LockFile(handle, byteOffset, length, exclusiveLock);
        Say($"{Name(handle)}: lock {length} at {byteOffset} exclusive={exclusiveLock}", status, watch);
        return status;
    }

    public NTStatus UnlockFile(object handle, long byteOffset, long length)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.UnlockFile(handle, byteOffset, length);
        Say($"{Name(handle)}: unlock {length} at {byteOffset}", status, watch);
        return status;
    }

    public NTStatus QueryDirectory(out List<QueryDirectoryFileInformation> result, object handle, string fileName, FileInformationClass informationClass)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.QueryDirectory(out result, handle, fileName, informationClass);
        Say($"{Name(handle)}: list \"{Printable(fileName)}\" as {informationClass}", status, watch, status == NTStatus.STATUS_SUCCESS ? $"{result?.Count ?? 0} entries" : null);
        return status;
    }

    public NTStatus GetFileInformation(out FileInformation result, object handle, FileInformationClass informationClass)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.GetFileInformation(out result, handle, informationClass);
        Say($"{Name(handle)}: get {informationClass}", status, watch, Describe(result));
        return status;
    }

    public NTStatus SetFileInformation(object handle, FileInformation information)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.SetFileInformation(handle, information);
        Say($"{Name(handle)}: set {information.FileInformationClass} {Describe(information)}", status, watch);
        return status;
    }

    public NTStatus GetFileSystemInformation(out FileSystemInformation result, FileSystemInformationClass informationClass)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.GetFileSystemInformation(out result, informationClass);
        Say($"volume: get {informationClass}", status, watch, result is FileFsAttributeInformation attributes ? $"0x{(uint)attributes.FileSystemAttributes:x8} ({attributes.FileSystemAttributes}) {Printable(attributes.FileSystemName)}" : null);
        return status;
    }

    public NTStatus SetFileSystemInformation(FileSystemInformation information)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.SetFileSystemInformation(information);
        Say($"volume: set {information.FileSystemInformationClass}", status, watch);
        return status;
    }

    public NTStatus GetSecurityInformation(out SecurityDescriptor result, object handle, SecurityInformation securityInformation)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.GetSecurityInformation(out result, handle, securityInformation);
        Say($"{Name(handle)}: get security 0x{(uint)securityInformation:x}", status, watch);
        return status;
    }

    public NTStatus SetSecurityInformation(object handle, SecurityInformation securityInformation, SecurityDescriptor securityDescriptor)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.SetSecurityInformation(handle, securityInformation, securityDescriptor);
        // The library hands over its record of the open file here, not the handle, so the name is not known.
        Say($"{Name(handle)}: set security 0x{(uint)securityInformation:x}", status, watch);
        return status;
    }

    public NTStatus NotifyChange(out object ioRequest, object handle, NotifyChangeFilter completionFilter, bool watchTree, int outputBufferSize, OnNotifyChangeCompleted onNotifyChangeCompleted, object context)
    {
        var watch = Stopwatch.StartNew(); string name = Name(handle);
        var status = inner.NotifyChange(out ioRequest, handle, completionFilter, watchTree, outputBufferSize, (result, buffer, state) =>
        {
            log($"smb store \"{share}\" {name}: watch ended -> {result}, {buffer?.Length ?? 0} bytes");
            onNotifyChangeCompleted(result, buffer, state);
        }, context);
        Say($"{name}: watch filter={completionFilter} tree={watchTree} buffer={outputBufferSize}", status, watch);
        return status;
    }

    public NTStatus Cancel(object ioRequest)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.Cancel(ioRequest);
        Say("cancel", status, watch);
        return status;
    }

    public NTStatus DeviceIOControl(object handle, uint ctlCode, byte[] input, out byte[] output, int maxOutputLength)
    {
        var watch = Stopwatch.StartNew();
        var status = inner.DeviceIOControl(handle, ctlCode, input, out output, maxOutputLength);
        Say($"{Name(handle)}: control 0x{ctlCode:x8} ({(IoControlCode)ctlCode}) input={input?.Length ?? 0}", status, watch, status == NTStatus.STATUS_SUCCESS ? $"{output?.Length ?? 0} out" : null);
        return status;
    }
}
