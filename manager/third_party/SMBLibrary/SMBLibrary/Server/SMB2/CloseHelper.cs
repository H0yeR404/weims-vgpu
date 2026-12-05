/* Copyright (C) 2017 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * 
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */
using System;
using System.Collections.Generic;
using System.IO;
using SMBLibrary.SMB2;
using Utilities;

namespace SMBLibrary.Server.SMB2
{
    internal class CloseHelper
    {
        internal static SMB2Command GetCloseResponse(CloseRequest request, ISMBShare share, SMB2ConnectionState state)
        {
            SMB2Session session = state.GetSession(request.Header.SessionID);
            OpenFileObject openFile = session.GetOpenFileObject(request.FileId);
            if (openFile == null)
            {
                state.LogToServer(Severity.Verbose, "Close failed. Invalid FileId. (SessionID: {0}, TreeID: {1}, FileId: {2})", request.Header.SessionID, request.Header.TreeID, request.FileId.Volatile);
                return new ErrorResponse(request.CommandName, NTStatus.STATUS_FILE_CLOSED);
            }

            // Changed by Weims on 2026-12-06: which file this is has to be asked while it is open, see below.
            long indexNumber = 0;
            if (request.PostQueryAttributes)
            {
                FileInformation identity;
                if (share.FileStore.GetFileInformation(out identity, openFile.Handle, FileInformationClass.FileInternalInformation) == NTStatus.STATUS_SUCCESS)
                {
                    indexNumber = ((FileInternalInformation)identity).IndexNumber;
                }
            }

            NTStatus closeStatus = share.FileStore.CloseFile(openFile.Handle);
            if (closeStatus != NTStatus.STATUS_SUCCESS)
            {
                state.LogToServer(Severity.Information, "Close: Closing '{0}{1}' failed. NTStatus: {2}. (SessionID: {3}, TreeID: {4}, FileId: {5})", share.Name, openFile.Path, closeStatus, request.Header.SessionID, request.Header.TreeID, request.FileId.Volatile);
                return new ErrorResponse(request.CommandName, closeStatus);
            }

            state.LogToServer(Severity.Information, "Close: Closed '{0}{1}'. (SessionID: {2}, TreeID: {3}, FileId: {4})", share.Name, openFile.Path, request.Header.SessionID, request.Header.TreeID, request.FileId.Volatile);
            session.RemoveOpenFile(request.FileId);
            CloseResponse response = new CloseResponse();
            // Changed by Weims on 2026-12-06: the attributes were put into the response without the flag that says
            // they are there, so a client had to take them for absent (macOS logs "Bad SMB 2/3 Server, did not return
            // close attributes" and asks again). They are read after the close, by the path the file was opened by,
            // and another open may have renamed the file since and put another in its place: they are returned only
            // if what is at that path now is the file that was closed.
            if (request.PostQueryAttributes && indexNumber != 0)
            {
                FileNetworkOpenInformation fileInfo = GetAttributesOfClosedFile(share.FileStore, openFile.Path, indexNumber, session.SecurityContext);
                if (fileInfo != null)
                {
                    response.Flags = CloseFlags.PostQueryAttributes;
                    response.CreationTime = fileInfo.CreationTime;
                    response.LastAccessTime = fileInfo.LastAccessTime;
                    response.LastWriteTime = fileInfo.LastWriteTime;
                    response.ChangeTime = fileInfo.ChangeTime;
                    response.AllocationSize = fileInfo.AllocationSize;
                    response.EndofFile = fileInfo.EndOfFile;
                    response.FileAttributes = fileInfo.FileAttributes;
                }
            }
            return response;
        }

        /// <summary>
        /// Added by Weims on 2026-12-06. The attributes of what is at the path now, or null if that cannot be opened
        /// or is not the file with this index number.
        /// </summary>
        private static FileNetworkOpenInformation GetAttributesOfClosedFile(INTFileStore fileStore, string path, long indexNumber, SecurityContext securityContext)
        {
            object handle;
            FileStatus fileStatus;
            NTStatus openStatus = fileStore.CreateFile(out handle, out fileStatus, path, (AccessMask)FileAccessMask.FILE_READ_ATTRIBUTES, 0, ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete, CreateDisposition.FILE_OPEN, 0, securityContext);
            if (openStatus != NTStatus.STATUS_SUCCESS)
            {
                return null;
            }
            FileInformation identity;
            FileInformation attributes = null;
            bool sameFile = fileStore.GetFileInformation(out identity, handle, FileInformationClass.FileInternalInformation) == NTStatus.STATUS_SUCCESS &&
                            ((FileInternalInformation)identity).IndexNumber == indexNumber &&
                            fileStore.GetFileInformation(out attributes, handle, FileInformationClass.FileNetworkOpenInformation) == NTStatus.STATUS_SUCCESS;
            fileStore.CloseFile(handle);
            return sameFile ? (FileNetworkOpenInformation)attributes : null;
        }
    }
}
