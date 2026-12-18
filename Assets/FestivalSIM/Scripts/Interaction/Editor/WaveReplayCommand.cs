using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FestivalSIM.Interaction.Core;
using FestivalSIM.Interaction.Toolkit;
using UnityEditor;
using UnityEngine;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

namespace FestivalSIM.Interaction.EditorTools
{
    /// <summary>
    /// 把录制数据逐帧喂给游戏里同一份挥手判断（WaveSample + WaveRecognizer），出报告
    /// -executeMethod FestivalSIM.Interaction.EditorTools.WaveReplayCommand.Run -recordingsDir 目录 -out 报告.csv
    ///   [-repetitions 每一下的起止.csv] [-labelMap 标签对照.csv] [-pause 拼来回时的停顿秒数]
    ///   [-strokeDistance 米] [-maxStrokeSeconds 秒] [-maxPauseSeconds 秒] [-strokesPerWave 下]
    /// 报告三种行：每段原样回放触发几次；挥手段每一下的单扫算不算合格的一下；单扫接上它的反向拼成来回认不认得出
    /// 阈值取挥手设置资产（没有时取代码默认值），命令行给的覆盖它
    /// </summary>
    public static class WaveReplayCommand
    {
        const float SynthFrameSeconds = 1f / 90f;
        static readonly string[] Hands = { "left", "right" };

        struct Sample
        {
            public float Time;
            public bool Eligible;
            public float Lateral;
        }

        struct Settings
        {
            public float StrokeDistance;
            public float MaxStrokeSeconds;
            public float MaxPauseSeconds;
            public float ReversalDistance;
            public int StrokesPerWave;
            public float CooldownSeconds;
            public float MaxDropBelowHead;
            public float OpenHandDistance;

            public WaveRecognizer Create(int strokes)
            {
                return new WaveRecognizer(StrokeDistance, MaxStrokeSeconds, MaxPauseSeconds, ReversalDistance, strokes, CooldownSeconds);
            }
        }

        static Settings s_settings;

        public static void Run()
        {
            int exitCode = 1;
            try
            {
                Replay();
                exitCode = 0;
            }
            catch (Exception exception)
            {
                Debug.LogError("[WaveReplay] " + exception);
            }
            finally
            {
                EditorApplication.Exit(exitCode);
            }
        }

        static void Replay()
        {
            string recordingsDir = Argument("-recordingsDir") ?? throw new ArgumentException("要给 -recordingsDir");
            string outPath = Argument("-out") ?? throw new ArgumentException("要给 -out");
            WaveSettings asset = WaveSettingsAsset.Load();
            Settings settings = new Settings
            {
                StrokeDistance = FloatArgument("-strokeDistance", asset != null ? asset.StrokeDistance : WaveRecognizer.DefaultStrokeDistance),
                MaxStrokeSeconds = FloatArgument("-maxStrokeSeconds", asset != null ? asset.MaxStrokeSeconds : WaveRecognizer.DefaultMaxStrokeSeconds),
                MaxPauseSeconds = FloatArgument("-maxPauseSeconds", asset != null ? asset.MaxPauseSeconds : WaveRecognizer.DefaultMaxPauseSeconds),
                ReversalDistance = asset != null ? asset.ReversalDistance : WaveRecognizer.DefaultReversalDistance,
                StrokesPerWave = (int)FloatArgument("-strokesPerWave", asset != null ? asset.StrokesPerWave : WaveRecognizer.DefaultStrokesPerWave),
                CooldownSeconds = asset != null ? asset.CooldownSeconds : WaveRecognizer.DefaultCooldownSeconds,
                MaxDropBelowHead = asset != null ? asset.MaxDropBelowHead : WaveSample.DefaultMaxDropBelowHead,
                OpenHandDistance = asset != null ? asset.OpenHandDistance : WaveSample.DefaultOpenHandDistance,
            };
            s_settings = settings;
            Debug.Log("[WaveReplay] 阈值来源：" + (asset != null ? WaveSettingsAsset.Path : "代码默认值") + "（命令行给的覆盖它）");
            float pause = FloatArgument("-pause", 0.2f);
            Dictionary<string, List<(float start, float end)>> repetitions = ReadRepetitions(Argument("-repetitions"));
            Dictionary<string, string> labels = ReadLabels(Argument("-labelMap"));

            StringBuilder report = new StringBuilder();
            report.AppendLine("kind,take,action,hand,rep,value1,value2,value3,detail");
            int sweeps = 0;
            int strokeOk = 0;
            int pairsOk = 0;
            int longPauseRejected = 0;
            foreach (string folder in Directory.GetDirectories(recordingsDir).OrderBy(path => path, StringComparer.Ordinal))
            {
                string take = Path.GetFileName(folder);
                string recorded = RecordedLabel(take);
                string action = labels.TryGetValue(recorded, out string actual) ? actual : recorded;
                Dictionary<string, List<Sample>> samples = ReadTake(folder);
                foreach (string hand in Hands)
                {
                    List<Sample> sequence = samples[hand];
                    if (!sequence.Any(sample => sample.Eligible))
                    {
                        continue;
                    }

                    List<float> triggers = Feed(settings.Create(settings.StrokesPerWave), sequence);
                    report.AppendLine(string.Join(",", "take", take, action, hand, "", Format(triggers.Count), "", "", string.Join(" ", triggers.Select(trigger => Format(trigger)))));
                    Debug.Log("[WaveReplay] " + take + " " + action + " " + hand + " triggers=" + triggers.Count + (triggers.Count > 0 ? " at " + string.Join(" ", triggers.Select(trigger => Format(trigger))) : ""));
                }

                if (action != "wave" || !repetitions.TryGetValue(take, out List<(float start, float end)> reps))
                {
                    continue;
                }

                for (int rep = 0; rep < reps.Count; rep++)
                {
                    List<Sample> sweep = ExtractSweep(samples["right"], reps[rep].start, reps[rep].end, out float amplitude, out float duration);
                    if (sweep.Count < 2)
                    {
                        continue;
                    }

                    sweeps++;
                    bool stroke = Feed(settings.Create(1), sweep).Count == 1;
                    int pairs = Feed(settings.Create(settings.StrokesPerWave), ThereAndBack(sweep, pause)).Count;
                    int longPause = Feed(settings.Create(settings.StrokesPerWave), ThereAndBack(sweep, settings.MaxPauseSeconds + 0.3f)).Count;
                    strokeOk += stroke ? 1 : 0;
                    pairsOk += pairs == 1 ? 1 : 0;
                    longPauseRejected += longPause == 0 ? 1 : 0;
                    report.AppendLine(string.Join(",", "sweep", take, action, "right", Format(rep + 1), Format(amplitude), Format(duration), stroke ? "1" : "0",
                        "pair=" + pairs + " longPause=" + longPause));
                    Debug.Log("[WaveReplay] " + take + " rep" + (rep + 1) + " amplitude=" + Format(amplitude) + " duration=" + Format(duration)
                        + " stroke=" + stroke + " pair=" + pairs + " longPause=" + longPause);
                }
            }

            File.WriteAllText(outPath, report.ToString(), new UTF8Encoding(true));
            Debug.Log("[WaveReplay] settings stroke=" + Format(settings.StrokeDistance) + " maxStroke=" + Format(settings.MaxStrokeSeconds)
                + " maxPause=" + Format(settings.MaxPauseSeconds) + " strokes=" + settings.StrokesPerWave + " synthPause=" + Format(pause));
            Debug.Log("[WaveReplay] sweeps " + sweeps + ": stroke ok " + strokeOk + ", pair recognized " + pairsOk + ", long pause rejected " + longPauseRejected);
            Debug.Log("WAVE_REPLAY_DONE " + outPath);
        }

        static List<float> Feed(WaveRecognizer recognizer, List<Sample> sequence)
        {
            List<float> triggers = new List<float>();
            foreach (Sample sample in sequence)
            {
                if (recognizer.Update(sample.Time, sample.Eligible, sample.Lateral))
                {
                    triggers.Add(sample.Time);
                }
            }

            return triggers;
        }

        // 这一下时间窗里右手第一个能判的样本到离它最远的样本，就是这一下的单扫（中间不能判的样本照原样留着）
        static List<Sample> ExtractSweep(List<Sample> sequence, float start, float end, out float amplitude, out float duration)
        {
            List<Sample> window = sequence.Where(sample => sample.Time >= start - 0.2f && sample.Time <= end + 0.2f).ToList();
            int first = window.FindIndex(sample => sample.Eligible);
            amplitude = 0f;
            duration = 0f;
            if (first < 0)
            {
                return new List<Sample>();
            }

            int farthest = first;
            for (int i = first; i < window.Count; i++)
            {
                if (window[i].Eligible && Math.Abs(window[i].Lateral - window[first].Lateral) > Math.Abs(window[farthest].Lateral - window[first].Lateral))
                {
                    farthest = i;
                }
            }

            amplitude = Math.Abs(window[farthest].Lateral - window[first].Lateral);
            duration = window[farthest].Time - window[first].Time;
            return window.GetRange(first, farthest - first + 1);
        }

        // 单扫 → 在最远处停 pause 秒 → 按原样倒着走回去：反扫和正扫一样远、一样快
        static List<Sample> ThereAndBack(List<Sample> sweep, float pause)
        {
            List<Sample> result = new List<Sample>(sweep);
            Sample end = sweep[sweep.Count - 1];
            float time = end.Time;
            for (float held = SynthFrameSeconds; held < pause; held += SynthFrameSeconds)
            {
                result.Add(new Sample { Time = end.Time + held, Eligible = true, Lateral = end.Lateral });
                time = end.Time + held;
            }

            float back = time + SynthFrameSeconds;
            for (int i = sweep.Count - 2; i >= 0; i--)
            {
                result.Add(new Sample { Time = back + (end.Time - sweep[i].Time), Eligible = sweep[i].Eligible, Lateral = sweep[i].Lateral });
            }

            return result;
        }

        // 每段的帧表给头的位姿，手部表给关节；按帧号对上
        static Dictionary<string, List<Sample>> ReadTake(string folder)
        {
            Dictionary<string, (Vector3 position, Quaternion rotation)> heads = new Dictionary<string, (Vector3, Quaternion)>();
            using (StreamReader reader = new StreamReader(Path.Combine(folder, "frames.csv"), Encoding.UTF8))
            {
                Dictionary<string, int> columns = Header(reader.ReadLine());
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] cells = line.Split(',');
                    heads[cells[columns["frame"]]] = (
                        Vector(cells, columns, "hmd.centereyeposition."),
                        new Quaternion(Number(cells, columns, "hmd.centereyerotation.x"), Number(cells, columns, "hmd.centereyerotation.y"),
                            Number(cells, columns, "hmd.centereyerotation.z"), Number(cells, columns, "hmd.centereyerotation.w")));
                }
            }

            Dictionary<string, List<Sample>> result = Hands.ToDictionary(hand => hand, hand => new List<Sample>());
            using (StreamReader reader = new StreamReader(Path.Combine(folder, "hands.csv"), Encoding.UTF8))
            {
                Dictionary<string, int> columns = Header(reader.ReadLine());
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] cells = line.Split(',');
                    if (!heads.TryGetValue(cells[columns["frame"]], out (Vector3 position, Quaternion rotation) head))
                    {
                        continue;
                    }

                    float time = Number(cells, columns, "t");
                    foreach (string hand in Hands)
                    {
                        result[hand].Add(Evaluate(cells, columns, hand, head.position, head.rotation, time));
                    }
                }
            }

            return result;
        }

        // 和 WaveDetector.Sample 同样的条件：手在追踪、能算横向位置、手掌不太低、手张开
        static Sample Evaluate(string[] cells, Dictionary<string, int> columns, string hand, Vector3 head, Quaternion rotation, float time)
        {
            Sample sample = new Sample { Time = time };
            Vector3 palm = Vector(cells, columns, hand + ".palm.p");
            if (cells[columns[hand + ".tracked"]] != "1" || !IsFinite(palm) || !IsFinite(head))
            {
                return sample;
            }

            if (!WaveSample.TryLateral(head, rotation, palm, out float lateral))
            {
                return sample;
            }

            Vector3 index = Vector(cells, columns, hand + ".indexTip.p");
            Vector3 middle = Vector(cells, columns, hand + ".middleTip.p");
            sample.Lateral = lateral;
            sample.Eligible = WaveSample.IsRaised(head, palm, s_settings.MaxDropBelowHead)
                && IsFinite(index) && IsFinite(middle)
                && WaveSample.IsOpen(palm, index, middle, s_settings.OpenHandDistance);
            return sample;
        }

        static Dictionary<string, int> Header(string line)
        {
            string[] names = line.TrimStart('\uFEFF').Split(',');
            Dictionary<string, int> columns = new Dictionary<string, int>();
            for (int i = 0; i < names.Length; i++)
            {
                columns[names[i]] = i;
            }

            return columns;
        }

        static Vector3 Vector(string[] cells, Dictionary<string, int> columns, string prefix)
        {
            return new Vector3(Number(cells, columns, prefix + "x"), Number(cells, columns, prefix + "y"), Number(cells, columns, prefix + "z"));
        }

        static float Number(string[] cells, Dictionary<string, int> columns, string name)
        {
            return float.TryParse(cells[columns[name]], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : float.NaN;
        }

        static bool IsFinite(Vector3 value)
        {
            return !(float.IsNaN(value.X) || float.IsNaN(value.Y) || float.IsNaN(value.Z));
        }

        static Dictionary<string, List<(float start, float end)>> ReadRepetitions(string path)
        {
            Dictionary<string, List<(float start, float end)>> result = new Dictionary<string, List<(float, float)>>();
            if (string.IsNullOrEmpty(path))
            {
                return result;
            }

            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            Dictionary<string, int> columns = Header(lines[0]);
            foreach (string line in lines.Skip(1).Where(line => line.Length > 0))
            {
                string[] cells = line.Split(',');
                string take = cells[columns["take"]];
                if (!result.TryGetValue(take, out List<(float, float)> list))
                {
                    list = new List<(float, float)>();
                    result[take] = list;
                }

                list.Add((Number(cells, columns, "start_s"), Number(cells, columns, "end_s")));
            }

            return result;
        }

        static Dictionary<string, string> ReadLabels(string path)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(path))
            {
                return result;
            }

            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            Dictionary<string, int> columns = Header(lines[0]);
            foreach (string line in lines.Skip(1).Where(line => line.Length > 0))
            {
                string[] cells = line.Split(',');
                result[cells[columns["recorded_label"]]] = cells[columns["actual_name"]];
            }

            return result;
        }

        // "20261208-195841_wave_right_001" → "wave_right"
        static string RecordedLabel(string take)
        {
            int first = take.IndexOf('_');
            int last = take.LastIndexOf('_');
            return first >= 0 && last > first ? take.Substring(first + 1, last - first - 1) : take;
        }

        static string Argument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
            {
                if (arguments[i] == name)
                {
                    return arguments[i + 1];
                }
            }

            return null;
        }

        static float FloatArgument(string name, float fallback)
        {
            string value = Argument(name);
            return value != null && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : fallback;
        }

        static string Format(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        static string Format(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
