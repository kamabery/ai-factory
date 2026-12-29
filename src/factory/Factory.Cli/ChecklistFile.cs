using System.Text;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>The checklist's state file, <c>checklist.json</c> (contract, "The checklist"). <c>checklist</c> alone writes it, under the machine's lock.</summary>
public static class ChecklistFile
{
    public static Checklist Read(IFactoryPaths paths, IFileStore files) => Checklist.Parse(files.ReadText(Of(paths)));

    public static void Write(IFactoryPaths paths, IFileStore files, Checklist list) => files.WriteAtomic(Of(paths), Encoding.UTF8.GetBytes(list.ToJson()));

    private static string Of(IFactoryPaths paths) => Path.Combine(paths.Home, "checklist.json");
}
