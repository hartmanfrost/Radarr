using System;
using System.IO;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.TorrentInfo;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.TorrentInfo
{
    // Fixtures were created with libtorrent 2.1 (create_torrent, piece length 16 KiB, two files):
    // hybrid_tail_padding: default hybrid v1+v2, libtorrent pads the last file as well.
    // v1_only: the same files with the v1_only flag.
    // hybrid_broken_v1: hybrid_tail_padding with one v1 piece hash removed (libtorrent rejects it).
    // hybrid_missing_pad: hybrid_tail_padding without the pad after the first file, piece count
    // adjusted to match (libtorrent rejects it: v1 and v2 file metadata do not match).
    [TestFixture]
    public class TorrentFileLoaderFixture : TestBase
    {
        private byte[] ReadTorrent(string name)
        {
            return File.ReadAllBytes(GetTestPath($"Files/Torrents/{name}.torrent"));
        }

        [Test]
        public void should_load_hybrid_torrent_with_tail_padding()
        {
            var infoHashes = TorrentFileLoader.Load(ReadTorrent("hybrid_tail_padding"));

            infoHashes.V1.ToHex().Should().BeEquivalentTo("df2ae653fda7485dd7dbf87b90e58f7f99c8e953");
            infoHashes.V2.ToHex().ToLowerInvariant().Should().Be("aa174fc8f43967cfc8c70c97b099b845d12eb1077a9e77f2698d03805c41e4f6");
        }

        [Test]
        public void should_return_v1_hash_of_hybrid_torrent_for_download_clients()
        {
            new TorrentFileInfoReader(TestLogger).GetHashFromTorrentFile(ReadTorrent("hybrid_tail_padding"))
                .Should().BeEquivalentTo("df2ae653fda7485dd7dbf87b90e58f7f99c8e953");
        }

        [Test]
        public void should_load_v1_torrent()
        {
            TorrentFileLoader.Load(ReadTorrent("v1_only")).V1.ToHex()
                .Should().BeEquivalentTo("6e77ac1c9c31892e76f118dd47dbaddfa0122988");
        }

        [Test]
        public void should_return_v1_hash_of_v1_torrent_for_download_clients()
        {
            new TorrentFileInfoReader(TestLogger).GetHashFromTorrentFile(ReadTorrent("v1_only"))
                .Should().BeEquivalentTo("6e77ac1c9c31892e76f118dd47dbaddfa0122988");
        }

        [Test]
        public void should_reject_hybrid_torrent_with_invalid_v1_part()
        {
            Assert.Throws<MonoTorrent.TorrentException>(() => TorrentFileLoader.Load(ReadTorrent("hybrid_broken_v1")));
        }

        [Test]
        public void should_reject_hybrid_torrent_without_padding_between_files()
        {
            Assert.Catch<Exception>(() => TorrentFileLoader.Load(ReadTorrent("hybrid_missing_pad")));
        }

        [Test]
        public void should_reject_non_torrent_data()
        {
            Assert.Catch<Exception>(() => TorrentFileLoader.Load(Encoding.UTF8.GetBytes("<html><body>login</body></html>")));
        }
    }
}
