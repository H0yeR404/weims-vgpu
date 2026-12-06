// SPDX-License-Identifier: GPL-2.0-or-later
// Shared folders, the requests macOS sends that the SMB library's own client cannot: several requests in one
// message, the later ones using the file the first one opened ("compounded related requests"), and what the
// server says about the volume. Finder reads and sets a file's Finder info with such chains. No guest is involved.
using System.Net;
using System.Net.Sockets;
using SMBLibrary;
using SMBLibrary.Client;
using SMBLibrary.Client.Authentication;
using SMBLibrary.NetBios;
using SMBLibrary.SMB2;
using Weims.Broker;
using Weims.Core;
using SmbAttributes = SMBLibrary.FileAttributes;

static class Compound
{
    /// <summary>A client that puts whole chains of requests on the wire and returns the chain of answers. SMB 2.1, not signed.</summary>
    sealed class ChainClient : IDisposable
    {
        public static readonly FileID Previous = new() { Persistent = ulong.MaxValue, Volatile = ulong.MaxValue };
        readonly TcpClient tcp = new(); readonly NetworkStream stream;
        ulong message, session; uint tree;

        public ChainClient(int port) { tcp.Connect(IPAddress.Loopback, port); stream = tcp.GetStream(); }
        public void Dispose() => tcp.Dispose();

        /// <summary>Sends the requests as one message; from the second on each is marked as related to the one before it.</summary>
        public List<SMB2Command> Send(params SMB2Command[] chain)
        {
            for (int i = 0; i < chain.Length; i++)
            {
                var header = chain[i].Header;
                header.MessageID = message++; header.Credits = 8; header.SessionID = session; header.TreeID = tree; header.IsRelatedOperations = i > 0;
            }
            Write(chain);
            return Receive(10000) ?? throw new Exception("FAIL: the server did not answer");
        }

        void Write(params SMB2Command[] chain)
        {
            var packet = new SessionMessagePacket { Trailer = SMB2Command.GetCommandChainBytes([.. chain]) }.GetBytes();
            stream.Write(packet, 0, packet.Length);
        }

        /// <summary>The next message from the server, or null when none comes in that time.</summary>
        public List<SMB2Command>? Receive(int milliseconds)
        {
            stream.ReadTimeout = milliseconds;
            var head = new byte[4];
            try { stream.ReadExactly(head, 0, 1); } catch (IOException) { return null; }
            stream.ReadTimeout = 10000; stream.ReadExactly(head, 1, 3);
            var body = new byte[head[1] << 16 | head[2] << 8 | head[3]]; stream.ReadExactly(body);
            return SMB2Command.ReadResponseChain(body, 0);
        }

        /// <summary>Cancels a request the server said it would answer later, the way a client does: under that request's own message number.</summary>
        public void Cancel(SMB2Command pending, ulong asyncId)
        {
            var cancel = new CancelRequest();
            cancel.Header.MessageID = pending.Header.MessageID; cancel.Header.SessionID = session; cancel.Header.IsAsync = true; cancel.Header.AsyncID = asyncId;
            Write(cancel);
        }

        public bool LogOn(string user, string password, string share)
        {
            var negotiate = new NegotiateRequest { SecurityMode = SecurityMode.SigningEnabled, ClientGuid = Guid.NewGuid(), ClientStartTime = DateTime.Now };
            negotiate.Dialects.Add(SMB2Dialect.SMB202); negotiate.Dialects.Add(SMB2Dialect.SMB210);
            if (Send(negotiate)[0] is not NegotiateResponse offered) return false;
            var ntlm = new NTLMAuthenticationClient(ShareServer.Accounts.ServerName, user, password, "cifs/127.0.0.1", AuthenticationMethod.NTLMv2);
            var answer = Send(new SessionSetupRequest { SecurityMode = SecurityMode.SigningEnabled, SecurityBuffer = ntlm.InitializeSecurityContext(offered.SecurityBuffer) })[0];
            if (answer is not SessionSetupResponse challenge || answer.Header.Status != NTStatus.STATUS_MORE_PROCESSING_REQUIRED) return false;
            session = answer.Header.SessionID;
            if (Send(new SessionSetupRequest { SecurityMode = SecurityMode.SigningEnabled, SecurityBuffer = ntlm.InitializeSecurityContext(challenge.SecurityBuffer) })[0].Header.Status != NTStatus.STATUS_SUCCESS) return false;
            var connected = Send(new TreeConnectRequest { Path = @"\\127.0.0.1\" + share })[0];
            tree = connected.Header.TreeID;
            return connected.Header.Status == NTStatus.STATUS_SUCCESS;
        }
    }

    const AccessMask ReadWrite = (AccessMask)0x00100183;     // read and write data, read and write attributes, synchronize: what macOS asks for to set Finder info
    static CreateRequest Open(string name, CreateDisposition disposition, AccessMask access = ReadWrite, ShareAccess share = ShareAccess.Read | ShareAccess.Delete, CreateOptions options = CreateOptions.FILE_NON_DIRECTORY_FILE)
        => new() { Name = name, DesiredAccess = access, ShareAccess = share, CreateDisposition = disposition, CreateOptions = options, ImpersonationLevel = ImpersonationLevel.Impersonation, FileAttributes = SmbAttributes.Normal };
    static NTStatus[] Statuses(List<SMB2Command> answers) => [.. answers.Select(a => a.Header.Status)];

    public static async Task Run(Action<bool, string> Check, string temp)
    {
        var folder = Path.Combine(temp, "compound"); Directory.CreateDirectory(Path.Combine(folder, "inside"));
        File.WriteAllText(Path.Combine(folder, "plain.txt"), "plain");
        var logged = new List<string>(); void Log(string line) { lock (logged) logged.Add(line); }
        var server = new ShareServer(new BrokerStatus(Environment.ProcessId), new RateLimit(0), Log, () => Integration.PortBase + 40);
        server.Configure([new ShareConfig("Work", folder, false)]);
        var sent = new MemoryStream();
        server.HelperConnected(new HelperSession(sent, "tester", "0.3.1", new HashSet<string> { ShareServer.Capability }));
        var offer = await Frames.Read(new MemoryStream(sent.ToArray()), 1 << 20, default);
        try
        {
            using var mac = new ChainClient((int)(offer.Number("port") ?? 0));
            Check(mac.LogOn(offer.Text("user") ?? "", offer.Text("password") ?? "", "Work"), "a client that sends chains of requests logs on");

            // What macOS does before it sets a file's Finder info: open the stream that holds it, creating it if
            // there is none, read it, close it. Reading the stream it just created ends at once, and macOS expects
            // the close after that to be carried out. If the close is answered with the read's error instead, macOS
            // takes the whole attempt for failed (its kernel logs error 96, programs get an input/output error), and
            // Finder ends a copy into the folder with error -36.
            var chain = Statuses(mac.Send(Open(@"plain.txt:AFP_AfpInfo", CreateDisposition.FILE_OPEN_IF), new ReadRequest { FileId = ChainClient.Previous, ReadLength = 60 }, new CloseRequest { FileId = ChainClient.Previous }));
            Console.WriteLine("INFO open a new stream, read it, close it: " + string.Join(", ", chain));
            Check(chain.SequenceEqual([NTStatus.STATUS_SUCCESS, NTStatus.STATUS_END_OF_FILE, NTStatus.STATUS_SUCCESS]), "after a read that ends at the end of the file, the close in the same chain is carried out");
            bool free = true;
            try { using var writer = new FileStream(Path.Combine(folder, "plain.txt:AFP_AfpInfo"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); } catch (IOException) { free = false; }
            Check(free, "and the stream is closed on this side: Windows opens it for writing");

            var info = new byte[60]; info[0] = (byte)'A'; info[1] = (byte)'F'; info[2] = (byte)'P';
            chain = Statuses(mac.Send(Open(@"plain.txt:AFP_AfpInfo", CreateDisposition.FILE_OPEN_IF), new WriteRequest { FileId = ChainClient.Previous, Data = info }, new CloseRequest { FileId = ChainClient.Previous }));
            Console.WriteLine("INFO open the stream, write it, close it: " + string.Join(", ", chain));
            Check(chain.All(s => s == NTStatus.STATUS_SUCCESS), "the Finder info is written in one chain");
            var back = mac.Send(Open(@"plain.txt:AFP_AfpInfo", CreateDisposition.FILE_OPEN, share: ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete), new ReadRequest { FileId = ChainClient.Previous, ReadLength = 60 }, new CloseRequest { FileId = ChainClient.Previous });
            Check(Statuses(back).All(s => s == NTStatus.STATUS_SUCCESS) && back[1] is ReadResponse read && read.Data.AsSpan().SequenceEqual(info), "and read back in another");

            // A request that fails for its own reasons does not end the chain either: the folder is closed after a search that found nothing.
            chain = Statuses(mac.Send(Open("inside", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateOptions.FILE_DIRECTORY_FILE),
                new QueryDirectoryRequest { FileId = ChainClient.Previous, FileName = "nothing of that name", FileInformationClass = FileInformationClass.FileIdBothDirectoryInformation, OutputBufferLength = 65536 }, new CloseRequest { FileId = ChainClient.Previous }));
            Console.WriteLine("INFO open a folder, search for a name that is not there, close it: " + string.Join(", ", chain));
            Check(chain.SequenceEqual([NTStatus.STATUS_SUCCESS, NTStatus.STATUS_NO_SUCH_FILE, NTStatus.STATUS_SUCCESS]), "after a search that finds nothing, the close in the same chain is carried out");

            // An open that fails still fails everything that was to use its file, with the open's own error.
            chain = Statuses(mac.Send(Open(@"missing.txt:AFP_AfpInfo", CreateDisposition.FILE_OPEN), new ReadRequest { FileId = ChainClient.Previous, ReadLength = 60 }, new CloseRequest { FileId = ChainClient.Previous }));
            Check(chain.All(s => s == NTStatus.STATUS_OBJECT_NAME_NOT_FOUND), "when the open fails, the requests after it fail with its error");
            // And a chain whose first request names no file has none to hand on.
            chain = Statuses(mac.Send(new EchoRequest(), new CloseRequest { FileId = ChainClient.Previous }));
            Check(chain.SequenceEqual([NTStatus.STATUS_SUCCESS, NTStatus.STATUS_INVALID_PARAMETER]), "a request for the file of a request that had none is refused");

            // Watching a folder, as Finder does for every folder it shows. The server answers at once that it will
            // answer later, and then once, when something in the folder changed. macOS finds the request that an
            // answer belongs to by its message number alone: an answer without it is dropped, Finder is never told
            // of the change, and macOS never asks to be told of the next one.
            var opened = mac.Send(Open("inside", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateOptions.FILE_DIRECTORY_FILE))[0] as CreateResponse;
            Check(opened != null, "the folder to watch opens");
            var watch = new ChangeNotifyRequest { FileId = opened!.FileId, OutputBufferLength = 65536, CompletionFilter = NotifyChangeFilter.FileName | NotifyChangeFilter.DirName | NotifyChangeFilter.LastWrite };
            var later = mac.Send(watch)[0];
            Check(later.Header.Status == NTStatus.STATUS_PENDING && later.Header.IsAsync && later.Header.MessageID == watch.Header.MessageID, "a watch is answered with a promise to answer later");
            File.WriteAllText(Path.Combine(folder, "inside", "made on the host.txt"), "new");
            var told = mac.Receive(5000);
            Console.WriteLine($"INFO the answer to a watch that began as message {watch.Header.MessageID} came as message {told?[0].Header.MessageID.ToString() ?? "(none)"}");
            Check(told is [ChangeNotifyResponse { Header.Status: NTStatus.STATUS_SUCCESS }] && told[0].Header.MessageID == watch.Header.MessageID && told[0].Header.IsAsync && told[0].Header.AsyncID == later.Header.AsyncID,
                "when the folder changes, the answer carries the message number of the watch");

            // Windows reports a change to a stream's size or content whenever a named stream is merely opened, and macOS,
            // which watches for those, reads the Finder info stream of every file in the folder when it is told of a
            // change: watched for as asked, a folder shown in Finder would be read without end. Reading a file's Finder
            // info must not end the watch on its folder; a new file must.
            Check(mac.Send(new CloseRequest { FileId = opened.FileId })[0].Header.Status == NTStatus.STATUS_SUCCESS, "the watched folder closes");
            File.WriteAllText(Path.Combine(folder, "inside", "noted.txt"), "noted"); File.WriteAllBytes(Path.Combine(folder, "inside", "noted.txt:AFP_AfpInfo"), info);
            opened = mac.Send(Open("inside", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateOptions.FILE_DIRECTORY_FILE))[0] as CreateResponse;
            Check(opened != null, "and opens again");
            const NotifyChangeFilter AsMacOS = NotifyChangeFilter.FileName | NotifyChangeFilter.DirName | NotifyChangeFilter.Attributes | NotifyChangeFilter.Creation | NotifyChangeFilter.Security | NotifyChangeFilter.StreamSize | NotifyChangeFilter.StreamWrite;
            watch = new ChangeNotifyRequest { FileId = opened!.FileId, OutputBufferLength = 65536, CompletionFilter = AsMacOS };
            later = mac.Send(watch)[0];
            Check(later.Header.Status == NTStatus.STATUS_PENDING, "the folder is watched the way macOS watches");
            chain = Statuses(mac.Send(Open(@"inside\noted.txt:AFP_AfpInfo", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete), new ReadRequest { FileId = ChainClient.Previous, ReadLength = 60 }, new CloseRequest { FileId = ChainClient.Previous }));
            var early = mac.Receive(700);
            Console.WriteLine("INFO a watch as macOS asks for it, after a file's Finder info was read: " + (early == null ? "still waiting" : $"ended with {early[0].Header.Status}"));
            Check(chain.All(s => s == NTStatus.STATUS_SUCCESS) && early == null, "reading a file's Finder info does not end the watch on its folder");
            File.WriteAllText(Path.Combine(folder, "inside", "another made on the host.txt"), "new");
            told = mac.Receive(5000);
            Check(told is [ChangeNotifyResponse { Header.Status: NTStatus.STATUS_SUCCESS }] && told[0].Header.MessageID == watch.Header.MessageID, "a file that appears does");

            // A watch that the client cancels is answered once, where the cancel is handled, and not a second time when the wait ends.
            // On a handle of its own: Windows keeps what else happened to the folder for the next watch on the first one.
            Check(mac.Send(new CloseRequest { FileId = opened.FileId })[0].Header.Status == NTStatus.STATUS_SUCCESS, "the folder closes once more");
            opened = mac.Send(Open("inside", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateOptions.FILE_DIRECTORY_FILE))[0] as CreateResponse;
            Check(opened != null, "and opens for the next watch");
            watch = new ChangeNotifyRequest { FileId = opened!.FileId, OutputBufferLength = 65536, CompletionFilter = NotifyChangeFilter.FileName };
            later = mac.Send(watch)[0];
            Check(later.Header.Status == NTStatus.STATUS_PENDING, "the folder is watched again");
            mac.Cancel(watch, later.Header.AsyncID);
            var cancelled = mac.Receive(5000);
            Check(cancelled is [{ Header.Status: NTStatus.STATUS_CANCELLED }] && cancelled[0].Header.MessageID == watch.Header.MessageID, "a cancelled watch is answered as cancelled, under its message number");
            Check(mac.Receive(700) == null, "and only once");

            // A folder that is closed while it is watched ends the watch, which is answered too.
            watch = new ChangeNotifyRequest { FileId = opened.FileId, OutputBufferLength = 65536, CompletionFilter = NotifyChangeFilter.FileName };
            later = mac.Send(watch)[0];
            var close = new CloseRequest { FileId = opened.FileId };
            var both = mac.Send(close); both.AddRange(mac.Receive(5000) ?? []);
            Check(later.Header.Status == NTStatus.STATUS_PENDING && both.Count == 2 && both.Any(a => a.Header.MessageID == close.Header.MessageID && a.Header.Status == NTStatus.STATUS_SUCCESS)
                && both.Any(a => a.Header.MessageID == watch.Header.MessageID && a.Header.Status == NTStatus.STATUS_NOTIFY_CLEANUP), "closing a watched folder answers the close and ends the watch under the watch's message number");

            // A stream of the share's top folder, which a client names ":name" with nothing before the colon, is still
            // refused as a name that cannot be: the library builds the wrong Windows name for it, and macOS can keep no
            // extended attribute on a share's top folder. This is left as it is on purpose. With the name put right, a
            // shared folder answers the question for its top folder's Finder info with "not found", and in the one
            // start of a guest with that change macOS could not use one of the shared folders until it was mounted
            // anew. Every volume macOS was seen to give up on so had answered "not found", which the share for copied
            // files did until it was made to answer as a shared folder does (docs/validation.md, 2026-12-06).
            chain = Statuses(mac.Send(Open(":AFP_AfpInfo", CreateDisposition.FILE_OPEN, (AccessMask)0x00100081, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete), new ReadRequest { FileId = ChainClient.Previous, ReadLength = 60 }, new CloseRequest { FileId = ChainClient.Previous }));
            Console.WriteLine("INFO a stream of the share's top folder: " + chain[0]);
            Check(chain.All(s => s == NTStatus.STATUS_OBJECT_NAME_INVALID), "a stream of the share's top folder is answered as before");

            // A close that asks for the file's attributes gets them, marked as given: without the mark a client has to
            // take them for absent, and macOS logs a bad server and asks again after every close.
            var made = mac.Send(Open("closing.txt", CreateDisposition.FILE_OPEN_IF, share: ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete), new WriteRequest { FileId = ChainClient.Previous, Data = "12345"u8.ToArray() });
            var kept = (made[0] as CreateResponse)?.FileId ?? default;
            var asked = mac.Send(new CloseRequest { FileId = kept, Flags = CloseFlags.PostQueryAttributes })[0] as CloseResponse;
            Check(Statuses(made).All(s => s == NTStatus.STATUS_SUCCESS) && asked is { Flags: CloseFlags.PostQueryAttributes, EndofFile: 5 } && asked.LastWriteTime != null && asked.CreationTime != null && (asked.FileAttributes & SmbAttributes.Directory) == 0,
                "a close that asks for the attributes gets them, with the flag that says so");
            kept = (mac.Send(Open("closing.txt", CreateDisposition.FILE_OPEN, share: ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete))[0] as CreateResponse)?.FileId ?? default;
            var plainly = mac.Send(new CloseRequest { FileId = kept })[0] as CloseResponse;
            Check(plainly is { Flags: 0, EndofFile: 0 } && plainly.LastWriteTime == null, "a close that does not ask gets none");
            // The server remembers the path a file was opened by. A file renamed away while it is open, with another
            // put in its place, must not be answered with that other file's attributes.
            kept = (mac.Send(Open("closing.txt", CreateDisposition.FILE_OPEN, share: ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete))[0] as CreateResponse)?.FileId ?? default;
            File.Move(Path.Combine(folder, "closing.txt"), Path.Combine(folder, "moved away.txt")); File.WriteAllText(Path.Combine(folder, "closing.txt"), "another file here");
            asked = mac.Send(new CloseRequest { FileId = kept, Flags = CloseFlags.PostQueryAttributes })[0] as CloseResponse;
            Check(asked is { Header.Status: NTStatus.STATUS_SUCCESS, Flags: 0, EndofFile: 0 }, "a file renamed away while it was open is not answered with the attributes of the file now in its place");
            kept = (mac.Send(Open("moved away.txt", CreateDisposition.FILE_OPEN, (AccessMask)0x00110080, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_DELETE_ON_CLOSE))[0] as CreateResponse)?.FileId ?? default;
            asked = mac.Send(new CloseRequest { FileId = kept, Flags = CloseFlags.PostQueryAttributes })[0] as CloseResponse;
            Check(asked is { Header.Status: NTStatus.STATUS_SUCCESS, Flags: 0 } && !File.Exists(Path.Combine(folder, "moved away.txt")), "nor is a file that the close deleted");
        }
        finally { server.Stop(); }
    }
}
