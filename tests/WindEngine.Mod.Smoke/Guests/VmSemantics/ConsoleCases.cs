namespace VmSemantics
{
    public static class ConsoleCases
    {
        public static int Validate()
        {
            var oldOut = Console.Out;
            var oldError = Console.Error;
            var oldIn = Console.In;
            try
            {
                using var output = new StringWriter { NewLine = "!" };
                using var error = new StringWriter();
                using var input = new StringReader("abc\ndef");
                Console.SetOut(output);
                Console.SetError(error);
                Console.SetIn(input);
                Console.WriteLine("{0}:{1}", 2, 3);
                Console.Error.Write("problem");
                if (output.ToString() != "2:3!" || error.ToString() != "problem" || Console.In.Peek() != 'a' ||
                    Console.Read() != 'a' || Console.ReadLine() != "bc" || Console.In.ReadToEnd() != "def" || Console.Read() != -1)
                {
                    throw new InvalidOperationException("Console stream redirect failed.");
                }

                return 42;
            }
            finally { Console.SetOut(oldOut); Console.SetError(oldError); Console.SetIn(oldIn); }
        }

        public static int RedirectSession()
        {
            int previous = Console.Read();
            Console.WriteLine("out");
            Console.Error.WriteLine("err");
            Console.SetOut(TextWriter.Null);
            Console.SetIn(new StringReader("g"));
            Console.Error.NewLine = "!";
            return previous;
        }

        public static int Dimensions() => Console.WindowWidth * 1000 + Console.WindowHeight;
    }
}
