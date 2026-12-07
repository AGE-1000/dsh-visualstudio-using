using System;
using System.Diagnostics;
using System.Threading;

namespace ConsoleSample
{
    internal static class Program
    {
        private static int Add(int a, int b)
        {
            return a + b;
        }

        private static void Main(string[] args)
        {
            Console.WriteLine("ConsoleSample start");
            int total = 0;
            for (int i = 0; i < 5; i++)
            {
                total = Add(total, i);
                Console.WriteLine("i=" + i + " total=" + total);
                Thread.Sleep(80);
            }

            Debug.WriteLine("total=" + total);
            Console.WriteLine("ConsoleSample done total=" + total);
        }
    }
}
