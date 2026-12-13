using System;
using System.Collections.Generic;
using System.IO;
using WinASM65.Graphics.Assets;
using WinASM65.Graphics.Systems;
using WinASM65.Designer.Rpc;

namespace WinASM65.Designer
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            args = LoadSystems(args);
            if (args.Length == 1 && (args[0] == "--server" || args[0] == "-server"))
                return RunServer();
            return Cli.Run(args, Console.Out, Console.Error);
        }

        /// <summary>
        /// Loads the machine description files of every <c>--systems folder</c>
        /// (any number, before or after the command) and returns the other
        /// arguments. A file that does not load is reported on stderr and skipped.
        /// </summary>
        private static string[] LoadSystems(string[] args)
        {
            List<string> rest = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--systems" && i + 1 < args.Length)
                {
                    foreach (AssetDiagnostic diagnostic in GraphicsSystems.LoadDirectory(args[++i]))
                        Console.Error.WriteLine(diagnostic.ToString());
                    continue;
                }
                rest.Add(args[i]);
            }
            return rest.ToArray();
        }

        /// <summary>
        /// Takes the raw standard streams for the protocol, then points Console.Out
        /// at stderr: anything printed would otherwise land in the middle of a
        /// message and break the framing.
        /// </summary>
        private static int RunServer()
        {
            Stream input = Console.OpenStandardInput();
            Stream output = Console.OpenStandardOutput();
            Console.SetOut(Console.Error);
            try
            {
                new DesignerServer(new MessageStream(input, output)).Run();
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine("designer: " + ex.Message);
            }
            return 0;
        }
    }
}
