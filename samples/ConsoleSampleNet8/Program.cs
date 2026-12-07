using System;
using System.Diagnostics;
using System.Threading;

namespace ConsoleSampleNet8
{
    internal static class Program
    {
        private static int Add(int a, int b) => a + b;

        private static void Main(string[] args)
        {
            Console.WriteLine("ConsoleSampleNet8 start");
            int total = 0;
            for (int i = 0; i < 5; i++)
            {
                total = Add(total, i);
                Console.WriteLine("i=" + i + " total=" + total);
                Thread.Sleep(80);
            }

            Debug.WriteLine("total=" + total);
            Console.WriteLine("ConsoleSampleNet8 done total=" + total);
        }
    }
}
