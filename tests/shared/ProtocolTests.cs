using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace RomCon.Tests
{
    public class ProtocolTests
    {
        static Frame Read(byte[] bytes) => FrameIO.Read(new MemoryStream(bytes));

        [Fact]
        public void FramesComeOutAsTheyWentIn()
        {
            var f = Read(new FrameBuilder(Proto.Key).U8(200).U16(65000).U32(4000000000).Str("héllo 😀").Bytes(new byte[] { 1, 2 }).Build());
            Assert.Equal(Proto.Key, f.Type);
            Assert.Equal(200, f.U8());
            Assert.Equal(65000, f.U16());
            Assert.Equal(4000000000, f.U32());
            Assert.Equal("héllo 😀", f.Str());
            Assert.Equal(new byte[] { 1, 2 }, f.Rest());
            Assert.False(f.HasMore);
        }

        [Fact]
        public void BadFramesAreRefused()
        {
            Assert.Null(Read(new byte[0]));
            Assert.Throws<InvalidDataException>(() => Read(new byte[] { 0, 0 }));
            Assert.Throws<InvalidDataException>(() => Read(new byte[] { 0xFF, 0xFF, 1 }));
            Assert.Throws<EndOfStreamException>(() => Read(new byte[] { 0, 5, 1, 2 }));
            Assert.Throws<InvalidDataException>(() => Read(new FrameBuilder(Proto.Key).U8(1).Build()).U32());
        }

        static string Upload(ClipboardUpload upload, IEnumerable<byte[]> frames, out bool done)
        {
            string text = null;
            done = false;
            foreach (byte[] frame in frames)
            {
                Assert.False(done);
                done = upload.Add(Read(frame), out text);
            }
            return text;
        }

        static List<byte[]> Pieces(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            int count = (bytes.Length + Proto.ClipChunk - 1) / Proto.ClipChunk;
            return Enumerable.Range(0, count).Select(i => new FrameBuilder(Proto.ClipboardSet).U16(i).U16(count)
                .Bytes(bytes, i * Proto.ClipChunk, System.Math.Min(Proto.ClipChunk, bytes.Length - i * Proto.ClipChunk)).Build()).ToList();
        }

        [Fact]
        public void ClipboardTextIsPutBackTogether()
        {
            var upload = new ClipboardUpload();
            string text = string.Concat(Enumerable.Repeat("Žluťoučký 😀\n", 3000));
            Assert.Equal(text, Upload(upload, Pieces(text), out bool done));
            Assert.True(done);

            // A missing piece loses that text, and not the next.
            var pieces = Pieces(text);
            pieces.RemoveAt(1);
            Upload(upload, pieces, out done);
            Assert.False(done);
            Assert.Equal(text, Upload(upload, Pieces(text), out done));

            Assert.Null(Upload(upload, Pieces(new string('x', Proto.MaxClipboardBytes + 1)), out done));
            Assert.True(done);
        }
    }
}
