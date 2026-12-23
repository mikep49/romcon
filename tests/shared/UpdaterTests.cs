using System;
using Xunit;

namespace RomCon.Tests
{
    public class UpdaterTests
    {
        const string Json = @"{
            ""tag_name"": ""v1.7.0"", ""html_url"": ""https://example.com/release"",
            ""assets"": [
                { ""name"": ""RomCon.apk"", ""browser_download_url"": ""https://example.com/apk"", ""digest"": ""sha256:11"" },
                { ""name"": ""RomCon.exe"", ""browser_download_url"": ""https://example.com/pc"", ""digest"": ""sha256:AB"" },
                { ""name"": ""RomCon-x86_64.AppImage"", ""browser_download_url"": ""https://example.com/pc"", ""digest"": ""sha256:AB"" }
            ] }";

        [Fact]
        public void FindsThisAppsDownload()
        {
            var release = Updater.ParseRelease(Json);
            Assert.Equal(new Version(1, 7, 0), release.Version);
            Assert.Equal("https://example.com/release", release.PageUrl);
            Assert.Equal("https://example.com/pc", release.Url);
            Assert.Equal("ab", release.Sha256);
        }

        [Fact]
        public void RefusesAnAnswerWithoutAVersion()
        {
            Assert.Throws<UpdateException>(() => Updater.ParseRelease("[]"));
            Assert.Throws<UpdateException>(() => Updater.ParseRelease("{\"tag_name\": \"latest\"}"));
            Assert.Null(Updater.ParseRelease("{\"tag_name\": \"v2.0\"}").Url);
        }

        [Theory]
        [InlineData("v1.2.3", "1.2.3")]
        [InlineData("1.2", "1.2.0")]
        [InlineData("v1.2.3-beta", "1.2.3")]
        [InlineData("beta", null)]
        [InlineData("", null)]
        [InlineData("v99999999999", null)]
        public void ReadsVersions(string tag, string version)
        {
            Assert.Equal(version, Updater.ParseVersion(tag)?.ToString());
        }

        [Fact]
        public void ChecksOnceADay()
        {
            var now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
            Assert.True(Updater.Due(now, DateTime.MinValue)); // never had an answer
            Assert.False(Updater.Due(now, now.AddHours(-23)));
            Assert.True(Updater.Due(now, now.AddHours(-24)));
            Assert.True(Updater.Due(now, now.AddHours(5)));   // the clock was put back
        }
    }
}
