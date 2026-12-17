using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Text.RegularExpressions;

namespace League.SpellMapper;

// Port of the inference feature construction in NeMo 1.23 BertExampleBuilder.
// Spaces use the previous subtoken. The final separator belongs to its own candidate.
internal record Candidate(string Text, int Start);
internal record Window(string Text, Candidate[] Options, List<int[]> Occurrences)
{
    public float[] Logits = [];
}
internal sealed class Network : IDisposable
{
    private readonly Dictionary<string, int> vocab;
    private readonly InferenceSession session;
    private sealed record Input(Window Window, long[][] Data);
    private static readonly string[] Names = ["input_ids","input_mask","segment_ids","input_ids_for_subwords",
        "input_mask_for_subwords","segment_ids_for_subwords","character_pos_to_subword_pos"];

    public Network(string path, int threads)
    {
        vocab = File.ReadLines(Path.Combine(path, "vocab.txt")).Select((w, i) => (w, i)).ToDictionary(p => p.w, p => p.i);
        using var opt = new SessionOptions { IntraOpNumThreads = threads, InterOpNumThreads = 1 };
        opt.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        session = new InferenceSession(Path.Combine(path, "SpellMapper.onnx"), opt);
    }
    public void Dispose() => session.Dispose();

    private Input Encode(Window window)
    {
        List<long> chars = [], segments = [], pieces = [], types = [], align = [];
        void Marker(string token, int group)
        {
            align.Add(pieces.Count);
            chars.Add(vocab[token]);
            pieces.Add(vocab[token]);
            segments.Add(group);
            types.Add(group);
        }
        Marker("[CLS]", 0);
        for (int group = 0; group <= 10; group++)
        {
            string text = group == 0 ? window.Text : window.Options[group - 1].Text;
            foreach (Match match in Regex.Matches(text, @"[a-z0-9]+|[^a-z0-9]"))
            {
                string token = match.Value;
                if (token == " ")
                {
                    chars.Add(vocab["_"]);
                    segments.Add(group);
                    align.Add(pieces.Count - 1);
                    continue;
                }
                for (int start = 0; start < token.Length;)
                {
                    int end = token.Length, id = 0;
                    while (end > start && !vocab.TryGetValue((start > 0 ? "##" : "") + token[start..end], out id))
                        end--;
                    if (end <= start)
                        throw new InvalidDataException("Character outside the SpellMapper vocabulary.");
                    for (int j = start; j < end; j++)
                    {
                        align.Add(pieces.Count);
                        chars.Add(vocab[token[j].ToString()]);
                        segments.Add(group);
                    }
                    pieces.Add(id);
                    types.Add(group);
                    start = end;
                }
            }
            Marker("[SEP]", group);
        }
        if (chars.Count > 512)
            throw new InvalidDataException("SpellMapper input exceeds 512 tokens.");
        return new(window, [chars.ToArray(),Enumerable.Repeat(1L,chars.Count).ToArray(),segments.ToArray(),
            pieces.ToArray(),Enumerable.Repeat(1L,pieces.Count).ToArray(),types.ToArray(),align.ToArray()]);
    }

    public void Run(IEnumerable<Window> windows, CancellationToken ct, Action<int>? progress = null)
    {
        var rows = windows.Select(Encode).OrderBy(x => x.Data[0].Length).ThenBy(x => x.Data[3].Length).ToArray();
        int count = 0;
        foreach (var batch in rows.Chunk(8))
        {
            ct.ThrowIfCancellationRequested();
            List<NamedOnnxValue> inputs = [];
            for (int f = 0; f < Names.Length; f++)
            {
                int width = batch.Max(x => x.Data[f].Length);
                long[] buffer = new long[batch.Length * width];
                for (int i = 0; i < batch.Length; i++)
                    batch[i].Data[f].CopyTo(buffer, i * width);
                inputs.Add(NamedOnnxValue.CreateFromTensor(Names[f], new DenseTensor<long>(buffer, [batch.Length, width])));
            }
            using var result = session.Run(inputs);
            var logits = (DenseTensor<float>)result.First().AsTensor<float>();
            for (int i = 0; i < batch.Length; i++)
            {
                var win = batch[i].Window;
                win.Logits = logits.Buffer.Slice((i * logits.Dimensions[1] + 1) * 11, win.Text.Length * 11).ToArray();
            }
            count += batch.Length;
            progress?.Invoke(count);
        }
    }
}
