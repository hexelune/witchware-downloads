// Orbitals PC Recomp, based on SwitchRecomp by MZ Labs. AGPL-3.0, see LICENSE.txt and NOTICE.txt.
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

if (args.Length != 1)
    return 2;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;
var dll = Path.GetFullPath(args[0]);
var folder = Path.GetDirectoryName(dll)!;
var context = AssemblyLoadContext.Default;
context.Resolving += (_, name) =>
{
    var file = Path.Combine(folder, name.Name + ".dll");
    return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
};
var entry = context.LoadFromAssemblyPath(dll).EntryPoint;
if (entry is null)
    return 2;

var replyWriter = Console.Out;
var errorWriter = Console.Error;
while (Console.ReadLine() is { } line)
{
    var request = JsonSerializer.Deserialize<string[]>(line);
    if (request is not { Length: 2 })
        return 2;

    using var errors = new StringWriter();
    int status;
    bool fatal = false;
    try
    {
        Console.SetOut(TextWriter.Null);
        Console.SetError(errors);
        status = entry.Invoke(null, new object[] { request }) is int code ? code : 0;
    }
    catch (TargetInvocationException error)
    {
        errors.WriteLine(error.InnerException ?? error);
        status = 1;
        fatal = true;
    }
    finally
    {
        Console.SetOut(replyWriter);
        Console.SetError(errorWriter);
    }

    replyWriter.WriteLine(JsonSerializer.Serialize(new { status, stderr = errors.ToString(), fatal }));
    replyWriter.Flush();
    if (fatal)
        return 1;
}
return 0;
