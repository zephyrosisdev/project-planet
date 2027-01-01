using System;
using System.IO;
using System.Threading;
using MassiveArmy.Industrial;

/// <summary>Short server sessions that end without a clean shutdown must not grow the journal for ever.</summary>
internal static class JournalGrowthChecks {
    const long Limit = 256 << 10;
    const int Sessions = 12, StepsPerSession = 90;

    internal static void Run(Action<bool,string> check) {
        string folder = Path.GetFullPath("TestResults/Multiplayer/journal-growth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            string unbounded = NewWorld(folder, "unbounded"), bounded = NewWorld(folder, "bounded");
            for (int session = 0; session < Sessions; session++) {
                unbounded = Session(unbounded, folder, "unbounded" + session, false, out _, out _, check);
                bounded = Session(bounded, folder, "bounded" + session, true, out long peak, out long step, check);
                // One entry may cross the limit before the next update looks at it.
                check(peak <= Limit + step * 2, "Journal stays within its limit in short session " + session);
            }
            long control = Length(unbounded), kept = Length(bounded);
            check(control > Limit * 4, "Without the size limit the same sessions leave a journal several limits long");
            check(kept <= Limit * 2, "The size limit leaves a bounded journal after every unclean exit");
            check(State(unbounded) == State(bounded), "Checkpointing by size does not change the recovered world");

            // The first update after opening a long inherited journal checkpoints it.
            string expected = State(unbounded);
            using (var authority = Open(unbounded)) {
                check(authority.CheckpointLongJournal(0) && !authority.CheckpointLongJournal(1000), "An inherited long journal is checkpointed at once, one checkpoint at a time");
                Published(unbounded, check);
                string before = Crash(unbounded, folder, "before-compaction");
                check(Length(before) == control && State(before) == expected, "A crash before compaction keeps the full journal and recovers the same world");
                Complete(authority, check);
                string after = Crash(unbounded, folder, "after-compaction");
                check(Length(after) == 0 && State(after) == expected, "A crash after compaction recovers the same world from the snapshot");
                authority.JournalCheckpointBytes = 1;
                authority.Step();
                check(!authority.CheckpointLongJournal(IndustrialAuthority.JournalCheckpointInterval - .01) && authority.CheckpointLongJournal(IndustrialAuthority.JournalCheckpointInterval), "Size checkpoints are spaced apart so a failing disk is not retried every tick");
                Complete(authority, check);
            }
        } finally { Directory.Delete(folder, true); }
    }

    static string NewWorld(string folder, string name) {
        string path = Path.Combine(folder, name + ".xml");
        using (var authority = new IndustrialAuthority(new IndustrialWorld(), path)) {
            authority.Save();
            var player = authority.RegisterSurvivor("journal-player", "Survivor", new FramePose { body = 1, y = 10000 }, "journal", "one");
            authority.World.multiplayer.ships.Add(new SurvivalShipState { entity = 1, owner = player.actor, physics = new string('p', 3000) });
            authority.PersistSurvivorState(player.actor);
        }
        return path;
    }

    static IndustrialAuthority Open(string path) => new IndustrialAuthority(IndustrialAuthority.Load(path), path) { JournalCheckpointBytes = Limit };

    // Plays a session and returns a copy of the files as a crash at its end would leave them.
    static string Session(string path, string folder, string name, bool limited, out long peak, out long largest, Action<bool,string> check) {
        peak = largest = 0;
        using (var authority = Open(path)) {
            double now = 0;
            for (int i = 0; i < StepsPerSession; i++) {
                bool saving = limited && authority.CheckpointLongJournal(now);
                long before = Length(path);
                Move(authority);
                peak = Math.Max(peak, Length(path)); largest = Math.Max(largest, Length(path) - before);
                // The entry accepted while the snapshot was being written survives as the tail.
                if (saving) { Complete(authority, check); check(Length(path) > 0 && Length(path) <= largest, "Compaction keeps the entry accepted during the save"); }
                now += IndustrialAuthority.JournalCheckpointInterval;
            }
            string live = IndustrialAuthority.Snapshot(authority.World), crashed = Crash(path, folder, name);
            long complete = Length(crashed);
            File.AppendAllText(crashed + ".journal", new string('A', 5000)); // The entry being written at the crash.
            check(State(crashed) == live && Length(crashed) == complete, "The world after an unclean exit matches the live world: " + name);
            return crashed;
        }
    }

    static void Move(IndustrialAuthority authority) {
        var session = authority.World.multiplayer; session.serverTick += 3; session.simulationSeconds += .1;
        session.ships[0].pose.x += 12.5; authority.World.actors[0].pose.x += .25;
        authority.Step();
    }

    static void Complete(IndustrialAuthority authority, Action<bool,string> check) => check(SpinWait.SpinUntil(authority.CompleteCheckpoint, TimeSpan.FromSeconds(10)), "Size checkpoint completes");

    // Waits until the snapshot covers the journal, without letting the authority compact it.
    static void Published(string path, Action<bool,string> check) {
        long last = 0;
        foreach (string line in File.ReadLines(Crash(path, Path.GetDirectoryName(path), "probe") + ".journal")) last++;
        check(last > 0 && SpinWait.SpinUntil(() => { try { return File.ReadAllText(path).Contains("<journalSequence>" + last + "<"); } catch (IOException) { return false; } }, TimeSpan.FromSeconds(10)), "The snapshot is durable before the journal is compacted");
    }

    static string Crash(string path, string folder, string name) {
        string copy = Path.Combine(folder, name + ".crash.xml");
        File.Copy(path, copy, true);
        using (var input = new FileStream(path + ".journal", FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var output = File.Create(copy + ".journal")) input.CopyTo(output);
        return copy;
    }

    static long Length(string path) => new FileInfo(path + ".journal").Length;
    static string State(string path) => IndustrialAuthority.Snapshot(IndustrialAuthority.Load(path));
}
