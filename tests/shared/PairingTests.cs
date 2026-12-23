using System;
using System.Threading;
using Xunit;

namespace RomCon.Tests
{
    public class PairingTests
    {
        static string Wrong(Pairing pairing) => pairing.Pin == "000000" ? "111111" : "000000";

        [Fact]
        public void ThePinWorksOnce()
        {
            var pairing = new Pairing();
            Assert.Equal(Pairing.Result.Closed, pairing.TryConsume("123456"));
            pairing.Start(TimeSpan.FromMinutes(1));
            string pin = pairing.Pin;
            Assert.Matches("^[0-9]{6}$", pin);
            Assert.Equal(Pairing.Result.WrongPin, pairing.TryConsume(Wrong(pairing)));
            Assert.Equal(Pairing.Result.Ok, pairing.TryConsume(" " + pin));
            Assert.Equal(Pairing.Result.Closed, pairing.TryConsume(pin));
        }

        [Fact]
        public void FiveWrongPinsClosePairing()
        {
            var pairing = new Pairing();
            pairing.Start(TimeSpan.FromMinutes(1));
            string pin = pairing.Pin, wrong = Wrong(pairing);
            for (int i = 0; i < 4; i++) Assert.Equal(Pairing.Result.WrongPin, pairing.TryConsume(wrong));
            Assert.Equal(Pairing.Result.TooManyAttempts, pairing.TryConsume(wrong));
            Assert.Equal(Pairing.Result.Closed, pairing.TryConsume(pin));
        }

        [Fact]
        public void ThePinRunsOut()
        {
            var pairing = new Pairing();
            pairing.Start(TimeSpan.FromMilliseconds(30));
            string pin = pairing.Pin;
            Thread.Sleep(80);
            Assert.False(pairing.IsActive);
            Assert.Equal(Pairing.Result.Closed, pairing.TryConsume(pin));
        }
    }
}
