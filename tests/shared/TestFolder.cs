using System;
using System.IO;

namespace RomCon.Tests
{
    /// <summary>A data folder of its own for one test, gone afterwards.</summary>
    sealed class TestFolder : IDisposable
    {
        public readonly string Dir = Path.Combine(Path.GetTempPath(), "romcon-test-" + Guid.NewGuid().ToString("N"));

        public string File(string name) => Path.Combine(Dir, name);

        public void Dispose()
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        }
    }
}
