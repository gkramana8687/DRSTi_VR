using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DRSTi
{
    /// <summary>
    /// Writes one CSV row per shot and a summary file at the end of the session.
    /// Editor: &lt;project&gt;/SessionLogs.  Build: Application.persistentDataPath/SessionLogs.
    /// </summary>
    public class SessionLogger : MonoBehaviour
    {
        public VRMissileLauncher launcher;
        public string traineeId = "trainee";

        public string FilePath { get; private set; }

        private StreamWriter writer;
        private string sessionId;
        private float sessionStart;
        private DateTime startedAt;
        private static readonly CultureInfo C = CultureInfo.InvariantCulture;

        void Start()
        {
            if (launcher == null) launcher = GetComponent<VRMissileLauncher>();

            string dir = Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SessionLogs"))
                : Path.Combine(Application.persistentDataPath, "SessionLogs");
            Directory.CreateDirectory(dir);

            startedAt = DateTime.Now;
            sessionId = startedAt.ToString("yyyyMMdd_HHmmss", C);
            sessionStart = Time.time;
            FilePath = Path.Combine(dir, "session_" + sessionId + ".csv");

            writer = new StreamWriter(FilePath, false, new UTF8Encoding(false));
            writer.WriteLine(string.Join(",",
                "session_id", "trainee", "shot", "wall_clock", "fire_time_s", "time_since_prev_shot_s",
                "azimuth_deg", "elevation_deg", "range_set_m", "apex_set_m", "launch_speed_mps",
                "predicted_tof_s", "actual_tof_s",
                "launch_x", "launch_y", "launch_z",
                "pred_impact_x", "pred_impact_y", "pred_impact_z",
                "impact_x", "impact_y", "impact_z",
                "target_id", "target_x", "target_y", "target_z", "target_range_m",
                "miss_distance_m", "result", "points", "total_score", "tide_signal", "tide_offset_m", "fired_on_hold"));
            writer.Flush();

            launcher.MissileImpacted += OnImpact;
            Debug.Log("[DRSTi] Session log: " + FilePath);
        }

        private void OnImpact(ShotRecord s)
        {
            if (writer == null) return;
            writer.WriteLine(string.Join(",",
                sessionId, Csv(traineeId), s.id.ToString(C), DateTime.Now.ToString("HH:mm:ss.fff", C),
                F(s.fireTime - sessionStart), F(s.timeSincePrevShot),
                F(s.yaw), F(s.elevation), F(s.rangeSet), F(s.apexSet), F(s.launchSpeed),
                F(s.predictedTof), F(s.actualTof),
                F(s.launchPos.x), F(s.launchPos.y), F(s.launchPos.z),
                F(s.predictedImpact.x), F(s.predictedImpact.y), F(s.predictedImpact.z),
                F(s.impactPos.x), F(s.impactPos.y), F(s.impactPos.z),
                s.targetId.ToString(C), F(s.targetPos.x), F(s.targetPos.y), F(s.targetPos.z), F(s.targetRange),
                F(s.missDistance), Csv(s.result), s.points.ToString(C), s.totalScore.ToString(C),
                Csv(s.tideSignal), F(s.tideOffset), s.tideSignal == "Red" ? "1" : "0"));
            writer.Flush();
        }

        void OnDestroy()
        {
            if (launcher != null) launcher.MissileImpacted -= OnImpact;
            if (writer == null) return;
            writer.Close();
            writer = null;

            var r = launcher != null ? launcher.Range : null;
            var sb = new StringBuilder();
            sb.AppendLine("DRSTi session summary");
            sb.AppendLine("Session:   " + sessionId);
            sb.AppendLine("Trainee:   " + traineeId);
            sb.AppendLine("Started:   " + startedAt.ToString("yyyy-MM-dd HH:mm:ss", C));
            sb.AppendLine("Duration:  " + (Time.time - sessionStart).ToString("0", C) + " s");
            if (launcher != null) sb.AppendLine("Shots fired: " + launcher.ShotsFired);
            if (r != null)
            {
                sb.AppendLine("Scored shots: " + r.Shots);
                sb.AppendLine("Direct hits:  " + r.DirectHits);
                sb.AppendLine("Near misses:  " + r.NearMisses);
                sb.AppendLine("Mean miss:    " + r.MeanMissDistance.ToString("0.0", C) + " m");
                sb.AppendLine("Total score:  " + r.TotalScore);
            }
            File.WriteAllText(Path.ChangeExtension(FilePath, null) + "_summary.txt", sb.ToString());
        }

        private static string F(float v) => v.ToString("0.###", C);
        private static string Csv(string s) => string.IsNullOrEmpty(s) ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
