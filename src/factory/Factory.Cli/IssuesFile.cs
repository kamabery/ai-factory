using System.Text;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>The issues' state file, <c>issues.json</c> (contract, "Issues"). <c>issue</c> alone writes it, under the machine's lock.</summary>
public static class IssuesFile
{
    public static IssueList Read(IFactoryPaths paths, IFileStore files) => IssueList.Parse(files.ReadText(Path.Combine(paths.Home, "issues.json")));

    public static void Write(IFactoryPaths paths, IFileStore files, IssueList list) =>
        files.WriteAtomic(Path.Combine(paths.Home, "issues.json"), Encoding.UTF8.GetBytes(list.ToJson()));
}
