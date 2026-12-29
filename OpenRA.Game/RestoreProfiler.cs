#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software and available
 * to you under the terms of the GNU General Public License as published
 * by the Free Software Foundation. This file is distributed in an
 * "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND.
 * See COPYING for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using OpenRA.Support;

namespace OpenRA
{
	/// <summary>
	/// Collects a per-phase breakdown of the work done while a game save is being restored.
	/// Restoring a save re-simulates the recorded game from the first frame, so the cost is
	/// proportional to the length of the recorded game. This makes it possible to attribute
	/// that cost to the phase and the trait that pays for it instead of guessing.
	/// </summary>
	public static class RestoreProfiler
	{
		/// <summary>True while the counters are being collected.</summary>
		public static bool Enabled { get; private set; }

		/// <summary>
		/// When set, the counters are also collected outside of a save restore, which makes it
		/// possible to compare the cost of a normal simulation with the cost of a restore.
		/// </summary>
		public static bool AlwaysProfile;

		/// <summary>Number of logic ticks attempted while restoring.</summary>
		public static long Ticks;

		/// <summary>Number of simulated frames produced while restoring.</summary>
		public static long Frames;

		/// <summary>Wall clock time spent inside the logic tick, in milliseconds.</summary>
		public static long TotalMs;

		/// <summary>Time spent processing the order stream, in milliseconds.</summary>
		public static long OrderMs;

		/// <summary>Time spent in the world simulation, in milliseconds.</summary>
		public static long WorldTickMs;

		/// <summary>Time spent in the order generator, in milliseconds.</summary>
		public static long OrderGeneratorMs;

		/// <summary>Time spent in the render side simulation, in milliseconds.</summary>
		public static long TickRenderMs;

		/// <summary>Time spent inside lua scripts, in milliseconds.</summary>
		public static long LuaMs;

		/// <summary>Time spent ticking the actor activities, in milliseconds.</summary>
		public static long ActivityMs;

		/// <summary>Time spent ticking the effects, in milliseconds.</summary>
		public static long EffectMs;

		/// <summary>Time spent in the traits that implement ITick, in milliseconds.</summary>
		public static long TraitTotalMs;

		/// <summary>Time spent in the traits that implement ITick, keyed by trait type name.</summary>
		public static readonly Dictionary<string, long> TraitMs = new();

		/// <summary>Number of trait tick calls, keyed by trait type name.</summary>
		public static readonly Dictionary<string, long> TraitCalls = new();

		/// <summary>Number of frames between two intermediate snapshots of the profile.</summary>
		public static int SnapshotInterval = 20000;

		public static long Now => Stopwatch.GetTimestamp();

		/// <summary>Resets the counters without changing whether the profiling is enabled.</summary>
		public static void Reset()
		{
			Ticks = 0;
			Frames = 0;
			TotalMs = 0;
			OrderMs = 0;
			WorldTickMs = 0;
			OrderGeneratorMs = 0;
			TickRenderMs = 0;
			LuaMs = 0;
			ActivityMs = 0;
			EffectMs = 0;
			TraitTotalMs = 0;
			TraitMs.Clear();
			TraitCalls.Clear();
		}

		public static void Start()
		{
			Reset();
			Enabled = true;
		}

		public static void Stop()
		{
			Enabled = false;
		}

		/// <summary>Returns the elapsed time since <paramref name="start"/> in milliseconds.</summary>
		public static long ElapsedMs(long start)
		{
			return (long)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
		}

		public static void AddTraitMs(string trait, long ms)
		{
			TraitMs.TryGetValue(trait, out var current);
			TraitMs[trait] = current + ms;

			TraitCalls.TryGetValue(trait, out var calls);
			TraitCalls[trait] = calls + 1;
		}

		/// <summary>
		/// Logs an intermediate snapshot of the profile, so that the hot spots can be identified
		/// long before a long restore has finished.
		/// </summary>
		public static void LogSnapshot()
		{
			Log.Write("debug", Summary());
			Log.Write("debug", "Slowest traits: " + SlowestTraits(30));

			// Write the full ranking to a separate file, so that the long tail of the trait
			// population can be analysed without having to parse the debug log.
			try
			{
				var path = Path.Combine(Platform.SupportDir, "Logs", "restore-traits.csv");
				var builder = new StringBuilder();
				builder.AppendLine("trait,total_ms,calls,ns_per_call");
				foreach (var kvp in TraitMs.OrderByDescending(kvp => kvp.Value))
				{
					var calls = TraitCalls.TryGetValue(kvp.Key, out var c) ? c : 0;
					var nsPerCall = calls > 0 ? (long)(1000000.0 * kvp.Value / calls) : 0;
					builder.AppendLine($"{kvp.Key},{kvp.Value},{calls},{nsPerCall}");
				}

				File.WriteAllText(path, builder.ToString());
			}
			catch (Exception e)
			{
				Log.Write("debug", "Failed to write restore-traits.csv: " + e.Message);
			}
		}

		public static string SlowestTraits(int count = 15)
		{
			var traits = TraitMs.OrderByDescending(kvp => kvp.Value).Take(count)
				.Select(kvp => $"{kvp.Key}={kvp.Value}ms/{(TraitCalls.TryGetValue(kvp.Key, out var c) ? c : 0)}calls")
				.ToArray();

			return string.Join(", ", traits);
		}

		/// <summary>Number of distinct trait types that were ticked.</summary>
		public static int TraitTypeCount => TraitMs.Count;

		/// <summary>Total number of trait tick calls.</summary>
		public static long TraitCallCount => TraitCalls.Values.Sum();

		public static string Summary()
		{
			return $"Restore profile: frames={Frames} ticks={Ticks} stalled={Ticks - Frames} total={TotalMs}ms"
				+ $" orders={OrderMs}ms world={WorldTickMs}ms (activities={ActivityMs}ms traits={TraitTotalMs}ms effects={EffectMs}ms)"
				+ $" ordergen={OrderGeneratorMs}ms tickrender={TickRenderMs}ms lua={LuaMs}ms"
				+ $" traittypes={TraitTypeCount} traitcalls={TraitCallCount}";
		}
	}
}
