using System;
using System.Diagnostics;
using System.Threading;

namespace HotspotSample
{
    internal static class Program
    {
        private static long Spin(int rounds)
        {
            long sum = 0;
            for (int i = 0; i < rounds; i++) sum += (i * 31) % 7;
            return sum;
        }

        private static void Main(string[] args)
        {
            Console.WriteLine("HotspotSample start");
            long acc = 0;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 45)
            {
                acc += Spin(200000);
                Thread.Sleep(1);
            }
            Console.WriteLine("done " + acc);
        }
    }
}
