# SMBLibrary in Weims

Weims.Broker serves a VM's shared folders to the macOS guest with [SMBLibrary](https://github.com/TalAloni/SMBLibrary),
an SMB server and client library by Tal Aloni, licensed under LGPL-3.0-or-later ([License.txt](License.txt); the GNU GPL
it refers to is in the repository's `licenses/GPL-3.0-or-later.txt`).

## What is here

| Folder | Content |
|---|---|
| `SMBLibrary/`, `Utilities/`, `SMBLibrary.Win32/` | Upstream's source at commit `582635541d2ec0c84eac5f66cbebd41e2d35c7ae` ("SMBLibrary 1.5.8.1", 2026-09-20), with **five files changed** (below); every other file is byte-identical to that commit. Upstream's tests, its server application and `SMBLibrary.Adapters` are not copied. |
| `projects/` | Weims' two project files, which build those sources for .NET 10 as `SMBLibrary.dll` (with `Utilities`, as upstream's release packages it) and `SMBLibrary.Win32.dll`. |

To check the copy against upstream (the only differences reported are the five files named below):

```bash
git clone https://github.com/TalAloni/SMBLibrary && git -C SMBLibrary checkout 582635541d2ec0c84eac5f66cbebd41e2d35c7ae
diff -r SMBLibrary/SMBLibrary manager/third_party/SMBLibrary/SMBLibrary
diff -r SMBLibrary/Utilities manager/third_party/SMBLibrary/Utilities
diff -r SMBLibrary/SMBLibrary.Win32 manager/third_party/SMBLibrary/SMBLibrary.Win32
```

## The changes to the source

All are marked in the source with "Changed by Weims" or "Added by Weims" and a date.

### `SMBLibrary/Server/SMBServer.SMB2.cs`

Changed by Weims on 2026-12-06: `ProcessSMB2RequestChain` handles several requests that arrive in one message, the
later ones using the file the first one opened. It failed every such request that came after one that had failed, with
that request's status and without carrying it out. Now only a Create that fails passes its status on, which is what
Windows does (smbtorture's `smb2.compound.related4` and `related6`); a request that fails for reasons of its own leaves
the ones after it alone. Found with macOS: to set a file's Finder info it opens the stream that holds it, creating it if
there is none, reads it and closes it, all in one message. The read of a stream just created ends with
`STATUS_END_OF_FILE`, which macOS expects and ignores; the Close was then answered with the same status, which macOS
takes for the failure of the whole attempt. Finder ended every copy into a shared folder with error -36, and `cp` could
not copy a file that carries Finder info.

### `SMBLibrary/Server/SMB2/ChangeNotifyHelper.cs`, `SMBLibrary/Server/ConnectionState/SMB2AsyncContext.cs`

Changed by Weims on 2026-12-06: the answer to a watch on a folder (ChangeNotify) comes in two parts, a promise at once
and the final response when something changed. The final response was sent with MessageId 0. A client that finds the
request an answer belongs to by that id, as macOS does, dropped it: Finder was never told of a change made on the host,
and macOS never asked to be told of the next one. The request's MessageId is now kept (`SMB2AsyncContext.MessageID`) and
put into the final response. Two things follow from the response now reaching its request: a watch that the client
cancelled is no longer answered a second time when its wait ends (the Cancel has answered it), and the response that
reports an error carries the session's id, without which it is not signed for a session that requires signing.

### `SMBLibrary/Server/SMB2/CloseHelper.cs`

Changed by Weims on 2026-12-06: a client may ask a Close to return the file's attributes. The library read them and put
them into the response, but did not set the flag that says they are there, so a client had to take them for absent.
macOS logged "Bad SMB 2/3 Server, did not return close attributes" for every file it closed and asked for the attributes
again. The flag is now set. The attributes are read after the close, by the path the file was opened by, and the
library does not learn of a rename made through another open: a file renamed away while it was open, with another put
in its place, would have been answered with that other file's attributes. So the file's index number is taken before
the close, and the attributes are returned only if what is at the path afterwards has the same one.

### `SMBLibrary/Server/SMBServer.cs`

Changed by Weims on 2026-11-25: `ReceiveCallback` handles the requests that arrived on a connection. An exception out
of that handling is thrown on a thread pool thread, where nothing catches it, and ends the process; what the requests
are is the client's choice. The call is now inside a `try`: the exception is logged as a warning and the connection it
came over is closed. Found when macOS connected to a share whose file store did not expect a control request that
names no file, and the broker was gone.

Changed by Weims on 2026-11-24: `ConnectRequestCallback` accepts a
connection and then calls `BeginAccept` on the listener again. When `Stop()` has closed the listener in between, that
call throws `ObjectDisposedException` on a thread pool thread, which ends the process. The broker stops and starts the
server while it runs (a helper leaves, the list of folders changes), so both such calls are now inside a `try` that
ignores that exception. Found by the broker's tests, where a connection arrived just before a stop.

## How Weims' build differs from upstream's release

The other differences are in `projects/`:

- It targets .NET 10 instead of .NET Framework 2.0, 4.0 and .NET Standard 2.0. .NET 10 has an `AesCcm` class of its own,
  so the project says that the name means upstream's `Utilities.AesCcm`, as it does in upstream's builds.
- `ENABLE_NTLMV1` is not defined: the server accepts NTLMv2 and nothing older.
- Compiler warnings are switched off: the code is upstream's, and its warnings are not acted on here.

Weims needs three more things the library does not offer as public settings. They are done outside the library, in
`manager/Weims.Broker/ShareServer.cs` and `GuardedStore.cs`:

- **A port other than 445.** The server's `Start` overload that takes a port is `protected internal`; the broker calls it
  from a class derived from `SMBServer`.
- **A limit on how fast a guest may write.** The server handles a connection's requests one after another on the thread
  that reads them, so a write that waits in the broker's file store keeps the server from reading more.
- **No watch for a change of a stream's size or content.** Windows reports such a change whenever a named stream is
  opened or closed, and macOS, told of a change in a folder, opens the Finder info stream of every file in it. The file
  store takes those two kinds of change out of what a client asks to be told of.

## Replacing the library

The two assemblies are shipped as separate files beside `Weims.Broker.exe`. To run the broker with a changed SMBLibrary,
edit the sources here, build `projects/SMBLibrary.Win32/SMBLibrary.Win32.csproj` with the .NET 10 SDK and replace
`SMBLibrary.dll` and `SMBLibrary.Win32.dll` in Manager's folder.
