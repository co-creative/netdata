using System.Text;

using Net.Code.ADONet.Tool.Cli;

// Output for scripts and agents is UTF-8 when it is redirected, whatever the console code page.
if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
if (Console.IsInputRedirected) Console.InputEncoding = new UTF8Encoding(false);

return await NetsqlCommandLine.RunAsync(args, Console.Out, Console.Error, ToolEnvironment.Process());
