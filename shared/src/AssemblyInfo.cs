using System.Runtime.CompilerServices;

// The tests in tests/ reach the parts of RomCon that nothing outside it needs.
[assembly: InternalsVisibleTo("RomCon.Tests")]
