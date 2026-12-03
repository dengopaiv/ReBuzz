using AtmaFileSystem;
using System;

namespace ReBuzzTests.Automation
{
    internal static class TestBinaries
    {
        /// <summary>
        /// The folder the tests run from. AbsoluteDirectoryPath.OfExecutingAssembly() asks for the calling
        /// assembly, which turns into the .NET runtime's own folder once the JIT has optimized the call:
        /// tests then failed at random in long runs.
        /// </summary>
        public static AbsoluteDirectoryPath Directory { get; } = AbsoluteDirectoryPath.Value(AppContext.BaseDirectory);
    }
}
