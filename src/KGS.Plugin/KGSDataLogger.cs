using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace KGS.Plugin
{
    /// <summary>Onboard data logging. Instruments push every produced
    /// sample to the bus; the bus forwards them here. Every guidance
    /// computer on the vessel that is powered, named and logging writes
    /// the sample into its own onboard cache as CSV rows (met,value).
    ///
    /// Cache layout: PluginData/Onboard/&lt;computerPartId&gt;/ holding one
    /// file per instrument per session plus meta.txt (mission name).
    /// Files are released into PluginData/Logs/&lt;mission&gt;/offline/ only
    /// when the vessel is recovered - or trickled back piecemeal by the
    /// playback transmitter, which frees memory as it goes.</summary>
    public static class KGSDataLogger
    {
        private static readonly object Sync = new object();
        private static readonly List<KGSModuleGuidanceComputer> computers =
            new List<KGSModuleGuidanceComputer>();

        private class WriterEntry
        {
            public StreamWriter writer;
            public string vesselId;
            public double lastMet = -1e18;
            public int rowsSinceFlush;
        }

        // computer part persistentId -> fieldId -> open writer
        private static readonly Dictionary<uint, Dictionary<string, WriterEntry>>
            open = new Dictionary<uint, Dictionary<string, WriterEntry>>();

        private const int FlushEveryRows = 100;   // ~2 s at 50 Hz
        private const double Mb = 1000000.0;      // decimal MB

        public static void RegisterComputer(KGSModuleGuidanceComputer c)
        {
            lock (Sync) { if (!computers.Contains(c)) computers.Add(c); }
        }

        public static void UnregisterComputer(KGSModuleGuidanceComputer c)
        {
            lock (Sync)
            {
                computers.Remove(c);
                CloseAll(c);
            }
        }

        public static string RootDir()
        {
            // logs live with the save they belong to: missions are
            // per-save, and so is the onboard cache of every vessel
            string save = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(save))
                return Path.Combine(KSPUtil.ApplicationRootPath,
                    "GameData/KerbalGuidanceSystems/PluginData");
            return Path.Combine(KSPUtil.ApplicationRootPath,
                "saves/" + save + "/logs");
        }

        public static string OnboardDir(uint computerPid)
        {
            // unreleased onboard cache - kept out of the logs tree
            // proper but still per-save
            string save = HighLogic.SaveFolder;
            if (string.IsNullOrEmpty(save))
                return Path.Combine(RootDir(),
                    ".onboard/" + computerPid.ToString("x8"));
            return Path.Combine(KSPUtil.ApplicationRootPath,
                "saves/" + save + "/kgs-onboard/" + computerPid.ToString("x8"));
        }

        /// <summary>Bus hook - called for every produced instrument
        /// sample. Cheap early-out when nothing is recording.</summary>
        public static void OnSample(string vesselId, KGS.Common.FieldDto field,
            double value, double ut)
        {
            if (computers.Count == 0) return;
            // snapshot under lock; file IO stays outside it
            KGSModuleGuidanceComputer[] cs;
            lock (Sync) { cs = computers.ToArray(); }
            foreach (var c in cs)
            {
                if (c == null || c.vessel == null) continue;
                if (c.vessel.id.ToString() != vesselId) continue;
                if (!c.IsRecording()) continue;
                WriteRow(c, field, value);
            }
        }

        private static void WriteRow(KGSModuleGuidanceComputer c,
            KGS.Common.FieldDto field, double value)
        {
            double cap = c.memoryMB * Mb;
            if (c.memoryUsedBytes >= cap) { c.memoryFull = true; return; }

            double met = c.vessel.missionTime;
            string vid = c.vessel.id.ToString();

            Dictionary<string, WriterEntry> perComputer;
            if (!open.TryGetValue(c.part.persistentId, out perComputer))
            {
                perComputer = new Dictionary<string, WriterEntry>();
                open[c.part.persistentId] = perComputer;
            }

            WriterEntry e;
            if (!perComputer.TryGetValue(field.id, out e))
            {
                e = OpenWriter(c, field, vid, met);
                if (e == null) return;
                perComputer[field.id] = e;
            }

            // session split: vessel identity changed (dock/undock) or
            // the mission clock jumped backwards - never on time warp
            if (e.vesselId != vid || met < e.lastMet - 0.001)
            {
                CloseWriter(e);
                e = OpenWriter(c, field, vid, met);
                if (e == null) { perComputer.Remove(field.id); return; }
                perComputer[field.id] = e;
            }

            string row = met.ToString("F2", CultureInfo.InvariantCulture)
                + "," + value.ToString("0.######", CultureInfo.InvariantCulture);
            e.writer.WriteLine(row);
            e.lastMet = met;
            int rowBytes = row.Length + 1;
            c.memoryUsedBytes += rowBytes;
            if (++e.rowsSinceFlush >= FlushEveryRows)
            {
                e.writer.Flush();
                e.rowsSinceFlush = 0;
            }
        }

        private static WriterEntry OpenWriter(KGSModuleGuidanceComputer c,
            KGS.Common.FieldDto field, string vesselId, double met)
        {
            try
            {
                string dir = OnboardDir(c.part.persistentId);
                Directory.CreateDirectory(dir);
                WriteMeta(c, dir);

                string key = field.key != null ? field.key : field.id;
                key = key.Replace('.', '-');
                string producer = field.id;
                int dot = producer.LastIndexOf('.');
                if (dot >= 0) producer = producer.Substring(dot + 1);
                string name = key + "_" + producer + "_"
                    + ((long)met).ToString("D12") + ".csv";
                var w = new StreamWriter(Path.Combine(dir, name), false);
                w.WriteLine("met,value");
                c.memoryUsedBytes += 10;
                return new WriterEntry { writer = w, vesselId = vesselId };
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KGS] logger failed to open file: " + ex.Message);
                return null;
            }
        }

        private static void WriteMeta(KGSModuleGuidanceComputer c, string dir)
        {
            string meta = Path.Combine(dir, "meta.txt");
            if (File.Exists(meta)) return;
            File.WriteAllText(meta, "mission=" + c.missionName + "\n");
        }

        private static void CloseWriter(WriterEntry e)
        {
            try { e.writer.Flush(); e.writer.Close(); } catch { }
        }

        private static void CloseAll(KGSModuleGuidanceComputer c)
        {
            Dictionary<string, WriterEntry> perComputer;
            if (!open.TryGetValue(c.part.persistentId, out perComputer)) return;
            foreach (var e in perComputer.Values) CloseWriter(e);
            open.Remove(c.part.persistentId);
        }

        /// <summary>Force-flush everything being written - called on
        /// saves/scene changes so little data is lost.</summary>
        public static void FlushAll()
        {
            foreach (var perComputer in open.Values)
                foreach (var e in perComputer.Values)
                {
                    try { e.writer.Flush(); } catch { }
                }
        }

        /// <summary>Erase a computer's onboard cache: close writers,
        /// delete files, zero the memory counter.</summary>
        public static void Erase(KGSModuleGuidanceComputer c)
        {
            CloseAll(c);
            string dir = OnboardDir(c.part.persistentId);
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*.csv"))
                        File.Delete(f);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KGS] erase failed: " + ex.Message);
            }
            c.memoryUsedBytes = 0;
            c.memoryFull = false;
        }

        /// <summary>Actual csv bytes currently in a computer's cache -
        /// used to reconcile the persisted counter after load.</summary>
        public static double CacheBytes(uint computerPid)
        {
            double total = 0;
            string dir = OnboardDir(computerPid);
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.GetFiles(dir, "*.csv"))
                        total += new FileInfo(f).Length;
            }
            catch { }
            return total;
        }

        // ---------------- online logging ----------------
        // Only frames actually transmitted to the dashboard land here:
        // the web server calls LogOnlineFrame when it produces a fresh
        // frame, so sparse bandwidth and blackouts are reflected
        // naturally. Written directly into the mission folder - no
        // onboard memory cost, no recovery needed.

        private static readonly Dictionary<string, WriterEntry> onlineOpen =
            new Dictionary<string, WriterEntry>();

        public static void LogOnlineFrame(string vesselId,
            List<KGS.Common.FieldDto> snap, double met)
        {
            if (computers.Count == 0) return;
            KGSModuleGuidanceComputer[] cs;
            lock (Sync) { cs = computers.ToArray(); }
            foreach (var c in cs)
            {
                if (c == null || c.vessel == null) continue;
                if (c.vessel.id.ToString() != vesselId) continue;
                if (!c.IsRecording()) continue;
                foreach (var f in snap)
                {
                    if (f.state != "active") continue;
                    WriteOnlineRow(c, f, f.value, met);
                }
            }
        }

        private static void WriteOnlineRow(KGSModuleGuidanceComputer c,
            KGS.Common.FieldDto field, double value, double met)
        {
            string vid = c.vessel.id.ToString();
            string wkey = c.part.persistentId.ToString("x8") + "|" + field.id;

            WriterEntry e;
            if (!onlineOpen.TryGetValue(wkey, out e)
                || e.vesselId != vid || met < e.lastMet - 0.001)
            {
                if (e != null) CloseWriter(e);
                e = OpenOnlineWriter(c, field, vid, met);
                if (e == null) { onlineOpen.Remove(wkey); return; }
                onlineOpen[wkey] = e;
            }

            string row = met.ToString("F2", CultureInfo.InvariantCulture)
                + "," + value.ToString("0.######", CultureInfo.InvariantCulture);
            e.writer.WriteLine(row);
            e.lastMet = met;
            if (++e.rowsSinceFlush >= FlushEveryRows)
            {
                e.writer.Flush();
                e.rowsSinceFlush = 0;
            }
        }

        private static WriterEntry OpenOnlineWriter(KGSModuleGuidanceComputer c,
            KGS.Common.FieldDto field, string vesselId, double met)
        {
            try
            {
                string mission = Sanitize(c.missionName);
                string dir = Path.Combine(RootDir(),
                    mission + "/online");
                Directory.CreateDirectory(dir);

                string key = field.key != null ? field.key : field.id;
                key = key.Replace('.', '-');
                string producer = field.id;
                int dot = producer.LastIndexOf('.');
                if (dot >= 0) producer = producer.Substring(dot + 1);
                string name = key + "_" + producer + "_"
                    + ((long)met).ToString("D12") + ".csv";
                string path = Path.Combine(dir, name);
                // parallel same-named computers: avoid clobbering
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    name = key + "_" + producer + "_" + ((long)met).ToString("D12")
                        + "_" + c.part.persistentId.ToString("x8") + ".csv";
                    path = Path.Combine(dir, name);
                }
                var w = new StreamWriter(path, true);
                if (new FileInfo(path).Length == 0)
                    w.WriteLine("met,value");
                return new WriterEntry { writer = w, vesselId = vesselId };
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KGS] online logger failed: " + ex.Message);
                return null;
            }
        }

        // ---------------- recovery release ----------------

        public static void OnSave(ConfigNode node)
        {
            FlushAll();
            foreach (var e in onlineOpen.Values)
            {
                try { e.writer.Flush(); } catch { }
            }
        }

        public static void OnVesselRecovered(ProtoVessel pv, bool quick)
        {
            if (pv == null) return;
            var pids = new HashSet<uint>();
            foreach (var ps in pv.protoPartSnapshots)
                pids.Add(ps.persistentId);

            string save = HighLogic.SaveFolder;
            string onboard = string.IsNullOrEmpty(save)
                ? Path.Combine(RootDir(), ".onboard")
                : Path.Combine(KSPUtil.ApplicationRootPath,
                    "saves/" + save + "/kgs-onboard");
            if (!Directory.Exists(onboard)) return;

            foreach (var dir in Directory.GetDirectories(onboard))
            {
                uint pid;
                string leaf = Path.GetFileName(dir);
                if (!uint.TryParse(leaf, NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out pid))
                    continue;
                if (!pids.Contains(pid)) continue;

                string mission = "unnamed";
                string meta = Path.Combine(dir, "meta.txt");
                try
                {
                    if (File.Exists(meta))
                        foreach (var line in File.ReadAllLines(meta))
                            if (line.StartsWith("mission="))
                                mission = line.Substring(8).Trim();
                }
                catch { }
                mission = Sanitize(mission);

                string dest = Path.Combine(RootDir(),
                    mission + "/offline");
                try
                {
                    Directory.CreateDirectory(dest);
                    foreach (var f in Directory.GetFiles(dir, "*.csv"))
                        MoveUnique(f, dest);
                    File.Delete(meta);
                    Directory.Delete(dir, true);
                    Debug.Log("[KGS] released onboard logs for mission '"
                        + mission + "' on recovery");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[KGS] recovery release failed: " + ex.Message);
                }
            }
        }

        private static void MoveUnique(string file, string destDir)
        {
            string name = Path.GetFileName(file);
            string dest = Path.Combine(destDir, name);
            int n = 1;
            while (File.Exists(dest))
            {
                dest = Path.Combine(destDir,
                    Path.GetFileNameWithoutExtension(name)
                    + "_" + n + Path.GetExtension(name));
                n++;
            }
            File.Move(file, dest);
        }

        public static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "unnamed";
            foreach (char ch in Path.GetInvalidFileNameChars())
                s = s.Replace(ch, '_');
            return s;
        }

        // ---------------- playback transmission ----------------
        // Streams stored rows oldest-first through the science
        // bandwidth share, appending progressively to the mission
        // offline log and freeing memory as rows leave. Cost model:
        // honest bit count of the csv bytes, 1 Mit = 1 Mbit.

        private const double BytesPerMit = 125000.0;

        private class Playback
        {
            public Queue<string> files = new Queue<string>();
            public StreamReader reader;
            public string currentPath;
            public StreamWriter appender;
            public double carry;   // fractional byte budget
        }

        private static readonly Dictionary<uint, Playback> playbacks =
            new Dictionary<uint, Playback>();

        public static bool PlaybackActive(uint computerPid)
        {
            return playbacks.ContainsKey(computerPid);
        }

        public static void StartPlayback(KGSModuleGuidanceComputer c)
        {
            uint pid = c.part.persistentId;
            if (playbacks.ContainsKey(pid)) return;
            string dir = OnboardDir(pid);
            if (!Directory.Exists(dir)) return;
            var files = new List<string>(Directory.GetFiles(dir, "*.csv"));
            if (files.Count == 0) return;
            files.Sort(StringComparer.Ordinal);
            var pb = new Playback();
            foreach (var f in files) pb.files.Enqueue(f);
            playbacks[pid] = pb;
        }

        public static void StopPlayback(uint computerPid)
        {
            Playback pb;
            if (!playbacks.TryGetValue(computerPid, out pb)) return;
            EndPlayback(pb);
            playbacks.Remove(computerPid);
        }

        private static void EndPlayback(Playback pb)
        {
            try { if (pb.reader != null) pb.reader.Close(); } catch { }
            try { if (pb.appender != null) pb.appender.Close(); } catch { }
        }

        /// <summary>Advance playback for one computer, consuming at
        /// most scienceAllocMits this tick. Link and power are checked
        /// by the computer module before calling.</summary>
        public static void TickPlayback(KGSModuleGuidanceComputer c,
            double scienceAllocMits, double dt)
        {
            uint pid = c.part.persistentId;
            Playback pb;
            if (!playbacks.TryGetValue(pid, out pb)) return;

            pb.carry += scienceAllocMits * BytesPerMit * dt;
            int budget = (int)pb.carry;
            if (budget <= 0) return;

            int sent = 0;
            while (sent < budget)
            {
                if (pb.reader == null)
                {
                    if (pb.files.Count == 0)
                    {
                        StopPlayback(pid);
                        break;
                    }
                    pb.currentPath = pb.files.Dequeue();
                    try { pb.reader = new StreamReader(pb.currentPath); }
                    catch { StopPlayback(pid); break; }
                    string mission = Sanitize(c.missionName);
                    string destDir = Path.Combine(RootDir(),
                        mission + "/offline");
                    try
                    {
                        Directory.CreateDirectory(destDir);
                        pb.appender = new StreamWriter(Path.Combine(destDir,
                            Path.GetFileName(pb.currentPath)), true);
                    }
                    catch { pb.appender = null; }
                }

                string line = pb.reader.ReadLine();
                if (line == null)
                {
                    pb.reader.Close();
                    pb.reader = null;
                    if (pb.appender != null)
                    {
                        pb.appender.Flush();
                        pb.appender.Close();
                        pb.appender = null;
                    }
                    try { File.Delete(pb.currentPath); } catch { }
                    continue;
                }

                int cost = line.Length + 1;
                if (sent + cost > budget) break;
                sent += cost;
                pb.carry -= cost;
                c.memoryUsedBytes -= cost;
                if (c.memoryUsedBytes < 0) c.memoryUsedBytes = 0;
                c.memoryFull = c.memoryUsedBytes >= c.memoryMB * Mb;
                if (pb.appender != null) pb.appender.WriteLine(line);
            }
            if (pb.appender != null) pb.appender.Flush();
        }
    }
}
