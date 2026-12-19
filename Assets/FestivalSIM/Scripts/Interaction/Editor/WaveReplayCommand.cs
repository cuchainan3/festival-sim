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
    /// 把录制数据逐帧喂给游戏里同一套挥手判断（WaveSample、WaveHandShape、WaveRecognizer），出报告
    /// -executeMethod FestivalSIM.Interaction.EditorTools.WaveReplayCommand.Run -recordingsDir 目录 -out 报告.csv
    ///   [-repetitions 每一下的起止.csv] [-labelMap 标签对照.csv] [-pause 拼来回时的停顿秒数]
    ///   [-strokeDistance 米] [-maxStrokeSeconds 秒] [-maxPauseSeconds 秒] [-strokesPerWave 下]
    ///   [-shapeDistance 距离,距离…] [-shapeRatio 比例,比例…]（给多个值时每种组合各出一行汇总）
    ///   [-writeReference WaveHandShapeReference.cs 的路径]（从录制数据重新生成手型参考）
    /// 报告：每段原样回放触发几次；每一下单扫够不够格、拼成来回认不认得出；别的手势的手型配上挥手的动作触发几次；留一下
    /// 还从挥手段重做手型参考，和代码里的 WaveHandShapeReference 比对
    /// 阈值取挥手设置资产（没有时取代码默认值），命令行给的覆盖它
    /// </summary>
    public static class WaveReplayCommand
    {
        const float SynthFrameSeconds = 1f / 90f;
        const int SwapOffsets = 12;
        static readonly string[] Hands = { "left", "right" };
        static readonly string[] JointNames =
        {
            "wrist", "thumbProximal", "thumbTip",
            "indexProximal", "indexIntermediate", "indexDistal", "indexTip",
            "middleProximal", "middleIntermediate", "middleDistal", "middleTip",
            "ringProximal", "ringIntermediate", "ringDistal", "ringTip",
            "littleProximal", "littleIntermediate", "littleDistal", "littleTip",
        };

        // 一帧一只手：在追踪、位置能判（能算横向位置、不太低）、手型的 7 项（算不出时为 null）
        struct Sample
        {
            public float Time;
            public bool Tracked;
            public bool Placed;
            public float Lateral;
            public float[] Shape;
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

            public WaveRecognizer Create(int strokes, float handShapeRatio)
            {
                WaveRecognizer recognizer = new WaveRecognizer();
                recognizer.Configure(StrokeDistance, MaxStrokeSeconds, MaxPauseSeconds, ReversalDistance, strokes, CooldownSeconds, handShapeRatio);
                return recognizer;
            }
        }

        // 手型的参考和松紧：参考默认是代码里录好的那份，留一下时换成另外 7 下做的；Ratio 是每一下里手型对的帧至少占多少
        sealed class ShapeRule
        {
            public float[] References;
            public float[] Scale;
            public float Distance;
            public float Ratio;
        }

        sealed class Take
        {
            public string Name;
            public string Action;
            public Dictionary<string, List<Sample>> Hands;
        }

        sealed class Sweep
        {
            public string Take;
            public int Rep;
            public List<Sample> Frames;
            public float Amplitude;
            public float Duration;
            public int RepIndex;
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
            s_settings = new Settings
            {
                StrokeDistance = FloatArgument("-strokeDistance", asset != null ? asset.StrokeDistance : WaveRecognizer.DefaultStrokeDistance),
                MaxStrokeSeconds = FloatArgument("-maxStrokeSeconds", asset != null ? asset.MaxStrokeSeconds : WaveRecognizer.DefaultMaxStrokeSeconds),
                MaxPauseSeconds = FloatArgument("-maxPauseSeconds", asset != null ? asset.MaxPauseSeconds : WaveRecognizer.DefaultMaxPauseSeconds),
                ReversalDistance = asset != null ? asset.ReversalDistance : WaveRecognizer.DefaultReversalDistance,
                StrokesPerWave = (int)FloatArgument("-strokesPerWave", asset != null ? asset.StrokesPerWave : WaveRecognizer.DefaultStrokesPerWave),
                CooldownSeconds = asset != null ? asset.CooldownSeconds : WaveRecognizer.DefaultCooldownSeconds,
                MaxDropBelowHead = asset != null ? asset.MaxDropBelowHead : WaveSample.DefaultMaxDropBelowHead,
            };
            List<float> distances = FloatListArgument("-shapeDistance", asset != null ? asset.HandShapeDistance : WaveHandShape.DefaultMaxDistance);
            List<float> ratios = FloatListArgument("-shapeRatio", asset != null ? asset.MinHandShapeRatio : WaveHandShape.DefaultMinRatio);
            Debug.Log("[WaveReplay] 阈值来源：" + (asset != null ? WaveSettingsAsset.Path : "代码默认值") + "（命令行给的覆盖它）");
            float pause = FloatArgument("-pause", 0.2f);
            Dictionary<string, List<(float start, float end)>> repetitions = ReadRepetitions(Argument("-repetitions"));
            Dictionary<string, string> labels = ReadLabels(Argument("-labelMap"));

            List<Take> takes = new List<Take>();
            foreach (string folder in Directory.GetDirectories(recordingsDir).OrderBy(path => path, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(folder);
                string recorded = RecordedLabel(name);
                takes.Add(new Take { Name = name, Action = labels.TryGetValue(recorded, out string actual) ? actual : recorded, Hands = ReadTake(folder) });
            }

            // 挥手段每一下：标注的时间窗里右手第一帧能判位置的到离它最远的一帧（和手型无关，手型由判断去管）
            List<Sweep> sweeps = new List<Sweep>();
            List<List<float[]>> repShapes = new List<List<float[]>>();
            foreach (Take take in takes.Where(take => take.Action == "wave" && repetitions.ContainsKey(take.Name)))
            {
                List<(float start, float end)> reps = repetitions[take.Name];
                for (int rep = 0; rep < reps.Count; rep++)
                {
                    List<Sample> right = take.Hands["right"];
                    repShapes.Add(right.Where(sample => sample.Time >= reps[rep].start && sample.Time <= reps[rep].end && sample.Tracked && sample.Shape != null)
                        .Select(sample => sample.Shape).ToList());
                    List<Sample> frames = ExtractSweep(right, reps[rep].start, reps[rep].end, out float amplitude, out float duration);
                    if (frames.Count >= 2)
                    {
                        sweeps.Add(new Sweep { Take = take.Name, Rep = rep + 1, Frames = frames, Amplitude = amplitude, Duration = duration, RepIndex = repShapes.Count - 1 });
                    }
                }
            }

            (float[] scale, float[] reference) rebuilt = Reference(repShapes);
            bool same = rebuilt.reference.Length == WaveHandShapeReference.Frames.Length
                && MaxDiff(rebuilt.reference, WaveHandShapeReference.Frames) < 1e-3f && MaxDiff(rebuilt.scale, WaveHandShapeReference.Scale) < 1e-3f;
            Debug.Log("[WaveReplay] 从 " + repShapes.Count + " 下挥手重做手型参考：" + repShapes.Sum(rep => rep.Count) + " 帧里留 " + rebuilt.reference.Length / WaveHandShape.FeatureCount
                + " 帧（去掉 " + Format(WaveHandShapeReference.NeighborDistance) + " 内邻居不到 " + WaveHandShapeReference.MinNeighbors + " 个的）；标准差 "
                + string.Join(" ", rebuilt.scale.Select(value => Format(value))) + "；和代码里的" + (same ? "一致" : "不一致（代码里 " + WaveHandShapeReference.Frames.Length / WaveHandShape.FeatureCount + " 帧）"));
            string referencePath = Argument("-writeReference");
            if (referencePath != null)
            {
                File.WriteAllText(referencePath, ReferenceSource(rebuilt.scale, rebuilt.reference, repShapes.Count, repShapes.Sum(rep => rep.Count)), new UTF8Encoding(false));
                Debug.Log("[WaveReplay] 写了手型参考 " + referencePath + "；重新编译后再回放一次，按新参考出结果");
            }

            // 别的手势的手型：每种动作两只手所有能算手型的帧
            Dictionary<string, List<float[]>> swapPools = takes.Where(take => take.Action != "wave" && take.Action != "check")
                .GroupBy(take => take.Action)
                .ToDictionary(group => group.Key, group => group.SelectMany(take => Hands.SelectMany(hand => take.Hands[hand]))
                    .Where(sample => sample.Tracked && sample.Shape != null).Select(sample => sample.Shape).ToList());

            StringBuilder report = new StringBuilder();
            report.AppendLine("kind,distance,ratio,take,action,hand,rep,value1,value2,value3,detail");
            StringBuilder grid = new StringBuilder();
            grid.AppendLine("distance,ratio,stroke_ok,pair_ok,long_pause_rejected,loo_pair_ok,raw_triggers_non_wave," + string.Join(",", swapPools.Keys.Select(key => "swap_" + key)));
            foreach (float distance in distances)
            {
                foreach (float ratio in ratios)
                {
                    ShapeRule shape = new ShapeRule { References = WaveHandShapeReference.Frames, Scale = WaveHandShapeReference.Scale, Distance = distance, Ratio = ratio };
                    string combo = Format(distance) + "," + Format(ratio);
                    int rawNonWave = 0;
                    foreach (Take take in takes)
                    {
                        foreach (string hand in Hands)
                        {
                            List<Sample> sequence = take.Hands[hand];
                            if (!sequence.Any(sample => sample.Tracked))
                            {
                                continue;
                            }

                            List<float> triggers = Feed(s_settings.Create(s_settings.StrokesPerWave, ratio), sequence, shape);
                            rawNonWave += take.Action != "wave" ? triggers.Count : 0;
                            report.AppendLine(string.Join(",", "take", combo, take.Name, take.Action, hand, "", Format(triggers.Count), "", "", string.Join(" ", triggers.Select(value => Format(value)))));
                        }
                    }

                    int strokeOk = 0;
                    int pairOk = 0;
                    int longPauseRejected = 0;
                    int looPairOk = 0;
                    for (int i = 0; i < sweeps.Count; i++)
                    {
                        Sweep sweep = sweeps[i];
                        bool stroke = Feed(s_settings.Create(1, ratio), sweep.Frames, shape).Count == 1;
                        int pairs = Feed(s_settings.Create(s_settings.StrokesPerWave, ratio), ThereAndBack(sweep.Frames, pause), shape).Count;
                        int longPause = Feed(s_settings.Create(s_settings.StrokesPerWave, ratio), ThereAndBack(sweep.Frames, s_settings.MaxPauseSeconds + 0.3f), shape).Count;
                        (float[] scale, float[] reference) others = Reference(repShapes.Where((_, index) => index != sweep.RepIndex).ToList());
                        ShapeRule loo = new ShapeRule { References = others.reference, Scale = others.scale, Distance = distance, Ratio = ratio };
                        int looPairs = Feed(s_settings.Create(s_settings.StrokesPerWave, ratio), ThereAndBack(sweep.Frames, pause), loo).Count;
                        strokeOk += stroke ? 1 : 0;
                        pairOk += pairs == 1 ? 1 : 0;
                        longPauseRejected += longPause == 0 ? 1 : 0;
                        looPairOk += looPairs == 1 ? 1 : 0;
                        report.AppendLine(string.Join(",", "sweep", combo, sweep.Take, "wave", "right", Format(sweep.Rep), Format(sweep.Amplitude), Format(sweep.Duration), stroke ? "1" : "0",
                            "pair=" + pairs + " longPause=" + longPause + " leaveOneOutPair=" + looPairs + " shapeFrames=" + Format(ShapeRate(sweep.Frames, shape))));
                    }

                    // 别的手势的手型配上挥手的动作：每一下拼成的来回，手型换成这种手势的帧（从池里不同位置开始各试一次）
                    List<string> swapCells = new List<string>();
                    foreach (KeyValuePair<string, List<float[]>> pool in swapPools)
                    {
                        int triggers = 0;
                        int trials = 0;
                        foreach (Sweep sweep in sweeps)
                        {
                            List<Sample> pair = ThereAndBack(sweep.Frames, pause);
                            for (int offset = 0; offset < SwapOffsets && pool.Value.Count > 0; offset++)
                            {
                                trials++;
                                triggers += Feed(s_settings.Create(s_settings.StrokesPerWave, ratio), SwapShapes(pair, pool.Value, offset * pool.Value.Count / SwapOffsets), shape).Count;
                            }
                        }

                        swapCells.Add(Format(triggers) + "/" + Format(trials));
                        report.AppendLine(string.Join(",", "swap", combo, "", pool.Key, "", "", Format(triggers), Format(trials), Format(pool.Value.Count), ""));
                    }

                    grid.AppendLine(string.Join(",", combo, Format(strokeOk), Format(pairOk), Format(longPauseRejected), Format(looPairOk), Format(rawNonWave), string.Join(",", swapCells)));
                    Debug.Log("[WaveReplay] distance=" + Format(distance) + " ratio=" + Format(ratio) + "：" + sweeps.Count + " 下里单扫够格 " + strokeOk + "、来回认出 " + pairOk
                        + "、停太久不算 " + longPauseRejected + "、留一下认出 " + looPairOk + "；别的动作原样回放触发 " + rawNonWave
                        + "；换手型（触发/次数）" + string.Join(" ", swapPools.Keys.Zip(swapCells, (key, cell) => key + "=" + cell)));
                }
            }

            File.WriteAllText(outPath, report.ToString(), new UTF8Encoding(true));
            File.WriteAllText(Path.ChangeExtension(outPath, ".grid.csv"), grid.ToString(), new UTF8Encoding(true));
            Debug.Log("[WaveReplay] settings stroke=" + Format(s_settings.StrokeDistance) + " maxStroke=" + Format(s_settings.MaxStrokeSeconds)
                + " maxPause=" + Format(s_settings.MaxPauseSeconds) + " strokes=" + s_settings.StrokesPerWave + " synthPause=" + Format(pause));
            Debug.Log("WAVE_REPLAY_DONE " + outPath);
        }

        // 和 WaveHandSampler.Sample 一样：在追踪、位置能判才数下数；手型对不对交给判断按每一下的比例算
        static List<float> Feed(WaveRecognizer recognizer, List<Sample> sequence, ShapeRule shape)
        {
            List<float> triggers = new List<float>();
            foreach (Sample sample in sequence)
            {
                bool eligible = sample.Tracked && sample.Placed;
                bool matched = sample.Shape != null && WaveHandShape.Matches(sample.Shape, shape.References, shape.Scale, shape.Distance);
                if (recognizer.Update(sample.Time, eligible, sample.Lateral, matched))
                {
                    triggers.Add(sample.Time);
                }
            }

            return triggers;
        }

        static float ShapeRate(List<Sample> frames, ShapeRule shape)
        {
            int count = frames.Count(sample => sample.Tracked);
            int matched = frames.Count(sample => sample.Tracked && sample.Shape != null && WaveHandShape.Matches(sample.Shape, shape.References, shape.Scale, shape.Distance));
            return count > 0 ? (float)matched / count : 0f;
        }

        // 参考：各下的帧放在一起，按全部帧的标准差归一化，去掉孤立帧（距离和邻居数取代码里参考的生成参数）
        static (float[] scale, float[] reference) Reference(List<List<float[]>> reps)
        {
            List<float[]> all = reps.SelectMany(rep => rep).ToList();
            float[] scale = WaveHandShape.Scale(all);
            return (scale, WaveHandShape.BuildReference(all, scale, WaveHandShapeReference.NeighborDistance, WaveHandShapeReference.MinNeighbors));
        }

        static float MaxDiff(float[] a, float[] b)
        {
            float worst = 0f;
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                worst = Math.Max(worst, Math.Abs(a[i] - b[i]));
            }

            return worst;
        }

        static string ReferenceSource(float[] scale, float[] reference, int reps, int frames)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("namespace FestivalSIM.Interaction.Core");
            text.AppendLine("{");
            text.AppendLine("    /// <summary>");
            text.AppendLine("    /// 录制的挥手手型：2026-12-08 录的 " + reps + " 下挥手（一个人、右手）共 " + frames + " 帧，去掉孤立帧后留 " + reference.Length / WaveHandShape.FeatureCount + " 帧");
            text.AppendLine("    /// 由 WaveReplayCommand 的 -writeReference 从录制数据生成，不手改；每帧 7 个数，顺序同 WaveHandShape.FeatureNames");
            text.AppendLine("    /// </summary>");
            text.AppendLine("    public static class WaveHandShapeReference");
            text.AppendLine("    {");
            text.AppendLine("        public const string Source = \"recordings/2026-12-08 wave_right_001, wave_right_002\";");
            text.AppendLine("        public const float NeighborDistance = " + Literal(WaveHandShapeReference.NeighborDistance) + ";");
            text.AppendLine("        public const int MinNeighbors = " + WaveHandShapeReference.MinNeighbors + ";");
            text.AppendLine();
            text.AppendLine("        public static readonly float[] Scale = { " + string.Join(", ", scale.Select(Literal)) + " };");
            text.AppendLine();
            text.AppendLine("        public static readonly float[] Frames =");
            text.AppendLine("        {");
            for (int start = 0; start < reference.Length; start += WaveHandShape.FeatureCount)
            {
                text.AppendLine("            " + string.Join(", ", reference.Skip(start).Take(WaveHandShape.FeatureCount).Select(Literal)) + ",");
            }

            text.AppendLine("        };");
            text.AppendLine("    }");
            text.AppendLine("}");
            return text.ToString();
        }

        static string Literal(float value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture) + "f";
        }

        // 位置和时间不变，手型从 pool 的 offset 处开始依次换上
        static List<Sample> SwapShapes(List<Sample> sequence, List<float[]> pool, int offset)
        {
            List<Sample> result = new List<Sample>(sequence.Count);
            for (int i = 0; i < sequence.Count; i++)
            {
                Sample sample = sequence[i];
                sample.Tracked = true;
                sample.Shape = pool[(offset + i) % pool.Count];
                result.Add(sample);
            }

            return result;
        }

        static List<Sample> ExtractSweep(List<Sample> sequence, float start, float end, out float amplitude, out float duration)
        {
            List<Sample> window = sequence.Where(sample => sample.Time >= start - 0.2f && sample.Time <= end + 0.2f).ToList();
            int first = window.FindIndex(sample => sample.Tracked && sample.Placed);
            amplitude = 0f;
            duration = 0f;
            if (first < 0)
            {
                return new List<Sample>();
            }

            int farthest = first;
            for (int i = first; i < window.Count; i++)
            {
                if (window[i].Tracked && window[i].Placed && Math.Abs(window[i].Lateral - window[first].Lateral) > Math.Abs(window[farthest].Lateral - window[first].Lateral))
                {
                    farthest = i;
                }
            }

            amplitude = Math.Abs(window[farthest].Lateral - window[first].Lateral);
            duration = window[farthest].Time - window[first].Time;
            return window.GetRange(first, farthest - first + 1);
        }

        // 单扫 → 在最远处照最后一帧停 pause 秒 → 按原样倒着走回去：反扫和正扫一样远、一样快
        static List<Sample> ThereAndBack(List<Sample> sweep, float pause)
        {
            List<Sample> result = new List<Sample>(sweep);
            Sample end = sweep[sweep.Count - 1];
            float time = end.Time;
            for (float held = SynthFrameSeconds; held < pause; held += SynthFrameSeconds)
            {
                Sample hold = end;
                hold.Time = end.Time + held;
                result.Add(hold);
                time = hold.Time;
            }

            float back = time + SynthFrameSeconds;
            for (int i = sweep.Count - 2; i >= 0; i--)
            {
                Sample sample = sweep[i];
                sample.Time = back + (end.Time - sweep[i].Time);
                result.Add(sample);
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
            Vector3[] joints = new Vector3[WaveHandShape.JointCount];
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
                        result[hand].Add(Evaluate(cells, columns, hand, head.position, head.rotation, time, joints));
                    }
                }
            }

            return result;
        }

        // 和 WaveHandSampler.Sample 同样的量：掌心在追踪；能算横向位置、不太低；19 个关节算手型
        static Sample Evaluate(string[] cells, Dictionary<string, int> columns, string hand, Vector3 head, Quaternion rotation, float time, Vector3[] joints)
        {
            Sample sample = new Sample { Time = time };
            Vector3 palm = Vector(cells, columns, hand + ".palm.p");
            if (cells[columns[hand + ".tracked"]] != "1" || !IsFinite(palm) || !IsFinite(head))
            {
                return sample;
            }

            sample.Tracked = true;
            if (WaveSample.TryLateral(head, rotation, palm, out float lateral))
            {
                sample.Lateral = lateral;
                sample.Placed = WaveSample.IsRaised(head, palm, s_settings.MaxDropBelowHead);
            }

            for (int i = 0; i < JointNames.Length; i++)
            {
                joints[i] = Vector(cells, columns, hand + "." + JointNames[i] + ".p");
                if (!IsFinite(joints[i]))
                {
                    return sample;
                }
            }

            float[] shape = new float[WaveHandShape.FeatureCount];
            Vector3 forward = Vector3.Transform(Vector3.UnitZ, rotation);
            if (WaveHandShape.TryMeasure(joints, hand == "left", forward, shape))
            {
                sample.Shape = shape;
            }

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

        static List<float> FloatListArgument(string name, float fallback)
        {
            string value = Argument(name);
            if (value == null)
            {
                return new List<float> { fallback };
            }

            return value.Split(',').Select(part => float.Parse(part, NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();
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
