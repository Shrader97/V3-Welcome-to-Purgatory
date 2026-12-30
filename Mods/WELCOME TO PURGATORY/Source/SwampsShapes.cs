// The Swamps: the shapes of the swamp areas and ponds. No game code in here.
using System;
using System.Collections.Generic;

namespace SwampsBiome
{
    public static class Shapes
    {
        public const int Cell = 64;
        const int MinArea = 1024;   // biome map pixels of 8 x 8 m, so 256 x 256 m

        // How muddy the ground is at a place, 0 to 1: soft patches of roughly 20 to 60 m
        public static float Mud(int x, int z)
        {
            double n = Smooth(x / 52.0, z / 52.0, 11) * 0.65 + Smooth(x / 23.0, z / 23.0, 47) * 0.35;
            double t = Math.Max(0, Math.Min(1, (n - 0.5) / 0.09));
            return (float)(t * t * (3 - 2 * t));
        }

        // How thick the reeds stand at a place, 0 to 1.7: groups of roughly 5 to 15 m
        public static float Reeds(int x, int z)
        {
            double n = Smooth(x / 9.0, z / 9.0, 83) * 0.7 + Smooth(x / 4.0, z / 4.0, 29) * 0.3;
            return (float)Math.Max(0, Math.Min(1.7, (n - 0.33) * 4.2));
        }

        static double Smooth(double x, double z, int seed)
        {
            int x0 = (int)Math.Floor(x), z0 = (int)Math.Floor(z);
            double u = x - x0, v = z - z0;
            u = u * u * (3 - 2 * u);
            v = v * v * (3 - 2 * v);
            double a = Dice(x0, z0, seed) * (1 - u) + Dice(x0 + 1, z0, seed) * u;
            double b = Dice(x0, z0 + 1, seed) * (1 - u) + Dice(x0 + 1, z0 + 1, seed) * u;
            return a * (1 - v) + b * v;
        }

        static double Dice(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (double)0x1000000;
            }
        }

        // Whole percentages that always add up to 100; the largest one takes the rounding difference
        public static int[] Percentages(int[] weights)
        {
            int total = 0, largest = 0, sum = 0;
            int[] result = new int[weights.Length];
            for (int i = 0; i < weights.Length; i++)
            {
                total += weights[i];
                if (weights[i] > weights[largest]) largest = i;
            }
            if (total <= 0) return result;
            for (int i = 0; i < weights.Length; i++) sum += result[i] = (int)Math.Round(weights[i] * 100.0 / total);
            result[largest] += 100 - sum;
            return result;
        }

        // Picks one side of every large connected area, with a wavy border
        public static bool[] TakePart(bool[] area, int width, int seed, float share)
        {
            bool[] result = new bool[area.Length], seen = new bool[area.Length];
            Random rnd = new Random(seed);
            List<int> part = new List<int>();
            for (int start = 0; start < area.Length; start++)
            {
                if (!area[start] || seen[start]) continue;
                part.Clear();
                part.Add(start);
                seen[start] = true;
                for (int n = 0; n < part.Count; n++)
                {
                    int x = part[n] % width, y = part[n] / width;
                    if (x > 0) Visit(area, seen, part, part[n] - 1);
                    if (x < width - 1) Visit(area, seen, part, part[n] + 1);
                    if (y > 0) Visit(area, seen, part, part[n] - width);
                    if (y < area.Length / width - 1) Visit(area, seen, part, part[n] + width);
                }
                if (part.Count < MinArea) continue;

                double angle = rnd.NextDouble() * Math.PI * 2, wave = rnd.NextDouble() * Math.PI * 2;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                double[] score = new double[part.Count];
                for (int i = 0; i < score.Length; i++)
                {
                    int x = part[i] % width, y = part[i] / width;
                    double across = x * sin - y * cos;
                    score[i] = x * cos + y * sin + 6 * Math.Sin(across * 0.09 + wave) + 3 * Math.Sin(across * 0.23 + wave * 2);
                }
                double[] sorted = (double[])score.Clone();
                Array.Sort(sorted);
                double limit = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * share))];
                for (int i = 0; i < score.Length; i++) if (score[i] < limit) result[part[i]] = true;
            }
            return result;
        }

        static void Visit(bool[] area, bool[] seen, List<int> part, int at)
        {
            if (!area[at] || seen[at]) return;
            seen[at] = true;
            part.Add(at);
        }

        const int Border = 20;    // the land next to the plains slopes down over this many pixels of 8 m
        const float Level = 44f, Rise = 7f;

        // Turns the mountains and hills of the plains into low, wide waves. Works on the average height of every 8 x 8 m.
        // weight: how much of the new ground to use, target: the new height, detail: how much of the small bumps stays
        public static void Flatten(float[] height, bool[] plains, bool[] wet, int width, out float[] weight, out float[] target, out float[] detail)
        {
            int rows = height.Length / width;
            int[] toPlains = Distance(plains, width, Border), toWater = Distance(wet, width, 10);
            weight = new float[height.Length];
            detail = new float[height.Length];
            float[] low = new float[height.Length];
            for (int i = 0; i < height.Length; i++)
            {
                int x = i % width, y = i / width, edge = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, rows - 1 - y));
                weight[i] = Ease(1f - toPlains[i] / (float)Border) * Ease((edge - 10) / 14f);   // the rim of the world stays
                detail[i] = 1f - 0.8f * Math.Max(Ease((toWater[i] - 2) / 8f), Ease((height[i] - Level) / 10f));   // no cliffs next to lakes either
                float h = height[i];
                if (h > Level) h = Level + Rise * (1f - (float)Math.Exp((Level - h) / Rise));
                else if (h < 36f && !wet[i]) h += (36f - Math.Min(3f, 36f - h) - h) * Ease((toWater[i] - 2) / 8f);   // dry cracks and craters
                low[i] = h;
            }
            target = (float[])low.Clone();
            for (int pass = 0; pass < 3; pass++) target = Blur(target, width, rows, 7);
            for (int i = 0; i < height.Length; i++)
            {
                float t = Ease((toWater[i] - 2) / 8f);     // shores stay as they are
                target[i] = low[i] + (target[i] - low[i]) * t;
            }
        }

        static float Ease(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return t * t * (3f - 2f * t);
        }

        // Distance to the nearest marked pixel, up to max
        static int[] Distance(bool[] marked, int width, int max)
        {
            const int one = 5, slant = 7;
            int rows = marked.Length / width;
            int[] d = new int[marked.Length];
            for (int i = 0; i < d.Length; i++) d[i] = marked[i] ? 0 : max * one;
            for (int i = 0; i < d.Length; i++)
            {
                int x = i % width;
                if (x > 0) d[i] = Math.Min(d[i], d[i - 1] + one);
                if (i < width) continue;
                d[i] = Math.Min(d[i], d[i - width] + one);
                if (x > 0) d[i] = Math.Min(d[i], d[i - width - 1] + slant);
                if (x < width - 1) d[i] = Math.Min(d[i], d[i - width + 1] + slant);
            }
            for (int i = d.Length - 1; i >= 0; i--)
            {
                int x = i % width;
                if (x < width - 1) d[i] = Math.Min(d[i], d[i + 1] + one);
                if (i < (rows - 1) * width)
                {
                    d[i] = Math.Min(d[i], d[i + width] + one);
                    if (x > 0) d[i] = Math.Min(d[i], d[i + width - 1] + slant);
                    if (x < width - 1) d[i] = Math.Min(d[i], d[i + width + 1] + slant);
                }
            }
            for (int i = 0; i < d.Length; i++) d[i] = (d[i] + one / 2) / one;
            return d;
        }

        static float[] Blur(float[] from, int width, int rows, int radius)
        {
            float[] mid = new float[from.Length], to = new float[from.Length];
            for (int y = 0; y < rows; y++) BlurLine(from, mid, y * width, 1, width, radius);
            for (int x = 0; x < width; x++) BlurLine(mid, to, x, width, rows, radius);
            return to;
        }

        static void BlurLine(float[] from, float[] to, int start, int step, int count, int radius)
        {
            double sum = 0;
            for (int i = -radius; i <= radius; i++) sum += from[start + Math.Max(0, Math.Min(count - 1, i)) * step];
            for (int i = 0; i < count; i++)
            {
                to[start + i * step] = (float)(sum / (2 * radius + 1));
                sum += from[start + Math.Min(count - 1, i + radius + 1) * step] - from[start + Math.Max(0, i - radius) * step];
            }
        }

        // Digs a pond of 1 to 2 m deep into a Cell x Cell piece of ground. Returns the water level, or 0 when the ground
        // is too steep. The water always lies below the whole shore, so it can't run out.
        public static int DigPond(float[] ground, Random rnd, out bool[] wet)
        {
            wet = new bool[ground.Length];
            double radius = 12 + rnd.NextDouble() * 12, p1 = rnd.NextDouble() * 6.28, p2 = rnd.NextDouble() * 6.28;
            double cx = Cell / 2 + (rnd.NextDouble() - 0.5) * 6, cy = Cell / 2 + (rnd.NextDouble() - 0.5) * 6;
            float depth = 1.5f + (float)rnd.NextDouble();

            double[] edge = new double[ground.Length];   // 0 in the middle, 1 on the shore
            float low = float.MaxValue, high = float.MinValue, shore = float.MaxValue;
            for (int i = 0; i < ground.Length; i++)
            {
                double dx = i % Cell - cx, dy = i / Cell - cy, a = Math.Atan2(dy, dx);
                double r = radius * (1 + 0.15 * Math.Sin(2 * a + p1) + 0.08 * Math.Sin(3 * a + p2));
                double dist = Math.Sqrt(dx * dx + dy * dy);
                edge[i] = dist / r;
                if (dist > r + 3) continue;
                low = Math.Min(low, ground[i]);
                high = Math.Max(high, ground[i]);
                if (edge[i] >= 1) shore = Math.Min(shore, ground[i]);
            }
            int level = (int)Math.Floor(shore) - 1;
            if (high - low > 4f || level < 10 || level > 200) return 0;

            for (int i = 0; i < ground.Length; i++)
            {
                if (edge[i] >= 1) continue;
                float t = (float)Math.Min(1, (1 - edge[i]) / 0.45);
                t = t * t * (3 - 2 * t);
                ground[i] = ground[i] * (1 - t) + (level - depth + 0.5f) * t;
                wet[i] = ground[i] - 0.5f <= level;   // same rule as the game's own lakes
            }
            return level;
        }
    }
}
