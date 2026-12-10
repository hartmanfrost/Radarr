using System;
using System.Collections.Generic;
using System.Linq;
using MonoTorrent;
using MonoTorrent.BEncoding;

namespace NzbDrone.Core.MediaFiles.TorrentInfo
{
    public static class TorrentFileLoader
    {
        // Validates .torrent contents and returns their info hashes.
        //
        // MonoTorrent 3.0.2 rejects BEP 52 hybrid (v1 + v2) torrents whose v1 file list
        // pads the LAST file to a piece boundary ("Inconsistent hybrid torrent, file padding
        // mismatch"). libtorrent 2.x writes exactly that layout, so every hybrid torrent made
        // by qBittorrent 5 fails here although libtorrent-based clients load it fine.
        // For such a torrent the checks libtorrent applies are done here instead: the piece
        // hash count matches the v1 length, every pad file pads its file to a piece boundary
        // (the last one included), and the v1 file list matches the v2 file tree. The v1 view
        // (info dictionary without the v2 keys) must also load. The hashes are taken from the
        // original raw info dictionary, which is what clients compute.
        public static InfoHashes Load(byte[] fileData)
        {
            try
            {
                return Torrent.Load(fileData).InfoHashes;
            }
            catch (TorrentException)
            {
                if (TryLoadHybridV1View(fileData, out var infoHashes))
                {
                    return infoHashes;
                }

                throw;
            }
        }

        private static bool TryLoadHybridV1View(byte[] fileData, out InfoHashes infoHashes)
        {
            infoHashes = null;

            try
            {
                var (torrent, rawInfoHashes) = BEncodedDictionary.DecodeTorrent(fileData);

                if (!torrent.TryGetValue("info", out var infoValue) || infoValue is not BEncodedDictionary info)
                {
                    return false;
                }

                var isHybrid = info.ContainsKey("meta version") &&
                               info.ContainsKey("file tree") &&
                               info.ContainsKey("pieces") &&
                               (info.ContainsKey("files") || info.ContainsKey("length"));

                if (!isHybrid)
                {
                    return false;
                }

                if (!IsConsistentHybrid(info))
                {
                    return false;
                }

                var v1Torrent = BEncodedValue.Clone(torrent);
                var v1Info = (BEncodedDictionary)v1Torrent["info"];
                v1Info.Remove("meta version");
                v1Info.Remove("file tree");
                v1Torrent.Remove("piece layers");

                // Throws if the v1 part cannot be loaded (names, paths, lengths).
                Torrent.Load(v1Torrent);

                infoHashes = new InfoHashes(InfoHash.FromMemory(rawInfoHashes.SHA1), InfoHash.FromMemory(rawInfoHashes.SHA256));

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsConsistentHybrid(BEncodedDictionary info)
        {
            if (info["piece length"] is not BEncodedNumber pieceLengthValue ||
                info["pieces"] is not BEncodedString pieces ||
                info["file tree"] is not BEncodedDictionary fileTree)
            {
                return false;
            }

            var pieceLength = pieceLengthValue.Number;

            if (pieceLength <= 0 || pieces.Span.Length % 20 != 0)
            {
                return false;
            }

            var v1Files = new List<(string Path, long Length)>();
            long totalLength;

            if (info.TryGetValue("files", out var filesValue))
            {
                if (filesValue is not BEncodedList files)
                {
                    return false;
                }

                totalLength = 0;
                long? unpadded = null;

                foreach (var fileValue in files)
                {
                    if (fileValue is not BEncodedDictionary file ||
                        file["length"] is not BEncodedNumber length ||
                        file["path"] is not BEncodedList path ||
                        length.Number < 0)
                    {
                        return false;
                    }

                    var isPad = file.TryGetValue("attr", out var attr) && attr is BEncodedString attrString && attrString.Text.Contains('p');

                    if (isPad)
                    {
                        // A pad file must follow a data file and pad it exactly to a piece boundary.
                        if (unpadded == null || length.Number != (pieceLength - (unpadded.Value % pieceLength)) % pieceLength)
                        {
                            return false;
                        }

                        unpadded = null;
                    }
                    else
                    {
                        // v2 aligns every file to a piece boundary, so a data file that does not
                        // end on one needs a pad file before the next data file.
                        if (unpadded != null && unpadded.Value % pieceLength != 0)
                        {
                            return false;
                        }

                        v1Files.Add((string.Join("/", path.Select(p => ((BEncodedString)p).Text)), length.Number));
                        unpadded = length.Number;
                    }

                    totalLength += length.Number;
                }
            }
            else if (info["length"] is BEncodedNumber singleLength)
            {
                totalLength = singleLength.Number;
                v1Files.Add((null, singleLength.Number));
            }
            else
            {
                return false;
            }

            var expectedPieces = (totalLength + pieceLength - 1) / pieceLength;

            if (pieces.Span.Length / 20 != expectedPieces)
            {
                return false;
            }

            var v2Files = new List<(string Path, long Length)>();

            if (!CollectFileTree(fileTree, null, v2Files))
            {
                return false;
            }

            if (v1Files.Count == 1 && v1Files[0].Path == null)
            {
                return v2Files.Count == 1 && v2Files[0].Length == v1Files[0].Length;
            }

            return v1Files.OrderBy(f => f.Path, StringComparer.Ordinal)
                .SequenceEqual(v2Files.OrderBy(f => f.Path, StringComparer.Ordinal));
        }

        private static bool CollectFileTree(BEncodedDictionary node, string prefix, List<(string Path, long Length)> files)
        {
            foreach (var (key, value) in node)
            {
                if (value is not BEncodedDictionary child)
                {
                    return false;
                }

                if (key.Span.Length == 0)
                {
                    // The empty key holds the file entry of the path built so far.
                    if (prefix == null || child["length"] is not BEncodedNumber length)
                    {
                        return false;
                    }

                    files.Add((prefix, length.Number));
                    continue;
                }

                var path = prefix == null ? key.Text : $"{prefix}/{key.Text}";

                if (!CollectFileTree(child, path, files))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
