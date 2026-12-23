using System.Linq;
using Xunit;

namespace RomCon.Tests
{
    public class ArtworkTests
    {
        static readonly byte[] One = { 1, 1, 1 }, Two = { 2, 2, 2 };

        static byte[] Jpeg(byte[] raw) => raw.Reverse().ToArray();

        [Fact]
        public void ChangesItsIdWithThePicture()
        {
            var art = new Artwork();
            art.Set("a", One, Jpeg);
            uint first = art.Id;
            Assert.NotEqual(0u, first);
            art.Set("b", One, Jpeg); // the next song of the album
            Assert.Equal(first, art.Id);
            art.Set("c", Two, Jpeg);
            Assert.NotEqual(first, art.Id);
            Assert.NotEqual(0u, art.Id);
            art.Set("d", null, Jpeg);
            Assert.Equal(0u, art.Id);
            Assert.Null(art.Jpeg);
        }

        [Fact]
        public void APictureThatFailsDoesNotLeaveTheLastTracks()
        {
            var art = new Artwork();
            art.Set("a", One, Jpeg);
            uint first = art.Id;
            art.Failed("a"); // read again and failed: it's still the right one
            Assert.Equal(first, art.Id);
            art.Failed("b");
            Assert.Equal(0u, art.Id);
            Assert.Null(art.Jpeg);
            art.Set("b", One, Jpeg);
            Assert.NotEqual(0u, art.Id);
            Assert.NotEqual(first, art.Id);
        }

        [Fact]
        public void APictureThatIsNoPictureShowsNothing()
        {
            var art = new Artwork();
            art.Set("a", One, raw => null);
            Assert.Equal(0u, art.Id);
        }
    }
}
