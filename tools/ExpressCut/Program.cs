using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kinshout.Api.Services;

var command = args.Length > 0 ? args[0] : "pick";
var editionPath = Arg(args, "--edition") ?? Path.GetFullPath(Path.Combine(
    AppContext.BaseDirectory,
    "..", "..", "..", "..", "express-remotion", "public", "edition.json"));
var feed = Arg(args, "--feed") ?? "https://kinoiserie.com/api/proxy/discussions";

try
{
    switch (command)
    {
        case "pick":
            await PickAsync(feed, editionPath);
            break;
        case "script":
            await ScriptAsync(editionPath);
            break;
        case "voice":
            await VoiceAsync(editionPath);
            break;
        case "prep":
            await PrepAsync(editionPath);
            break;
        default:
            throw new InvalidOperationException("Use pick, script, voice, or prep.");
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

return 0;

static async Task PickAsync(string feed, string editionPath)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
    var candidates = new List<ExpressStoryCandidate>();
    var drafts = new Dictionary<Guid, DraftPost>();
    for (var page = 1; page <= 12; page++)
    {
        using var response = await http.GetAsync($"{feed}?sort=recent&pageSize=50&page={page}");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.GetArrayLength() == 0)
            break;

        foreach (var item in items.EnumerateArray())
        {
            var play = PlayUrl(item);
            if (!ExpressEditionSelector.IsHostedVideo(play))
                continue;

            var source = item.TryGetProperty("source", out var sourceNode) ? sourceNode : default;
            var id = item.GetProperty("id").GetGuid();
            var title = ReadString(item, "title") ?? "";
            var body = ReadString(item, "body") ?? "";
            var arrived = ReadDate(source, "importedAt");
            var author = ReadString(source, "originalAuthor");
            var candidate = new ExpressStoryCandidate(
                id,
                title,
                body,
                ReadString(item, "communitySlug"),
                author,
                play,
                arrived,
                ReadLong(source, "viewCount"),
                ReadInt(source, "engagementScore"));
            candidates.Add(candidate);
            drafts[id] = new DraftPost
            {
                Title = title,
                Body = body,
                Author = author,
                VideoUrl = play ?? "",
                SourceUrl = ReadString(source, "externalUrl"),
            };
        }
    }

    var now = DateTime.UtcNow;
    var selection = ExpressEditionSelector.Select(candidates, now);
    var edition = new EditionFile
    {
        Product = "express",
        Language = "fr",
        PrivateReview = true,
        WindowHours = selection.WidenedTo48Hours ? 48 : 24,
        Widened = selection.WidenedTo48Hours,
        GeneratedAt = now,
        Intro = "Mbote Congo ! Voici l'essentiel de votre actualité avec Kinoiserie.",
        Conclusion = "C'était Kinoiserie. Retrouvez toute l'actualité sur Kinoiserie.com. À demain !",
        Stories = selection.Stories.Select(story =>
        {
            var draft = drafts[story.Id];
            var category = ExpressEditionSelector.CategoryOf(story);
            return new StoryFile
            {
                Id = story.Id,
                Category = category,
                CategoryLabel = ExpressEditionSelector.CategoryLabel(category),
                Headline = ExpressEditionSelector.Headline(story.Title),
                Narration = draft.Body.Trim(),
                SourceBody = draft.Body.Trim(),
                Author = draft.Author ?? "",
                Credit = string.IsNullOrWhiteSpace(draft.Author) ? "TikTok" : $"TikTok · @{draft.Author}",
                SourceUrl = draft.SourceUrl ?? "",
                VideoUrl = AbsoluteVideo(draft.VideoUrl),
                ArrivedAt = story.ArrivedAt,
                SourceViews = story.SourceViews,
                SourceEngagement = story.SourceEngagement,
            };
        }).ToList(),
    };

    WriteEdition(editionPath, edition);
    Console.WriteLine($"Express: {edition.Stories.Count} story(s), window {edition.WindowHours}h, written to {editionPath}");
}

static async Task ScriptAsync(string editionPath)
{
    var edition = ReadEdition(editionPath);
    var key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    if (string.IsNullOrWhiteSpace(key))
        throw new InvalidOperationException("OPENAI_API_KEY is required to write the narration.");

    var model = Environment.GetEnvironmentVariable("OPENAI_MODEL");
    if (string.IsNullOrWhiteSpace(model))
        model = "gpt-4o-mini";

    var facts = string.Join(
        "\n",
        edition.Stories.Select(story =>
            $"id: {story.Id}\ntitre: {story.Headline}\ntexte: {story.SourceBody}"));
    var prompt = """
        Écris la narration parlée d'un journal Kinoiserie en français.
        Utilise uniquement les faits des textes fournis. N'invente aucun nom, lieu, date ou chiffre.
        Phrases courtes, ton chaud, pas de formule générique, pas de question au public.
        Deux ou trois phrases par sujet, entre 25 et 40 mots.
        Garde l'introduction et la conclusion telles quelles, sauf une toute petite variation naturelle.
        Réponds en JSON : {"intro":"...","conclusion":"...","stories":[{"id":"...","narration":"...","phrases":["...","..."]}]}
        Chaque phrase fait au plus huit mots.
        """ + "\n\nIntroduction imposée : " + edition.Intro
        + "\nConclusion imposée : " + edition.Conclusion
        + "\n\n" + facts;

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    var body = JsonSerializer.Serialize(new
    {
        model,
        temperature = 0.2,
        response_format = new { type = "json_object" },
        messages = new object[]
        {
            new { role = "system", content = "Tu écris une narration de journal court. JSON uniquement. Aucun fait hors du texte source." },
            new { role = "user", content = prompt },
        },
    });
    using var response = await http.PostAsync(
        "https://api.openai.com/v1/chat/completions",
        new StringContent(body, Encoding.UTF8, "application/json"));
    var payload = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode)
        throw new InvalidOperationException($"OpenAI script failed ({(int)response.StatusCode}).");

    using var doc = JsonDocument.Parse(payload);
    var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
        ?? throw new InvalidOperationException("OpenAI returned an empty script.");
    using var script = JsonDocument.Parse(content);
    var root = script.RootElement;
    if (root.TryGetProperty("intro", out var intro) && intro.GetString() is { Length: > 0 } introText)
        edition.Intro = introText.Trim();
    if (root.TryGetProperty("conclusion", out var conclusion) && conclusion.GetString() is { Length: > 0 } conclusionText)
        edition.Conclusion = conclusionText.Trim();

    if (root.TryGetProperty("stories", out var stories))
    {
        foreach (var story in stories.EnumerateArray())
        {
            var id = story.GetProperty("id").GetGuid();
            var target = edition.Stories.FirstOrDefault(item => item.Id == id);
            if (target is null)
                continue;
            var narration = story.GetProperty("narration").GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(narration))
                target.Narration = narration;
            if (story.TryGetProperty("phrases", out var phrases) && phrases.ValueKind == JsonValueKind.Array)
            {
                target.Phrases = phrases.EnumerateArray()
                    .Select(phrase => phrase.GetString()?.Trim())
                    .Where(phrase => !string.IsNullOrWhiteSpace(phrase))
                    .Cast<string>()
                    .ToList();
            }
        }
    }

    foreach (var story in edition.Stories.Where(story => story.Phrases.Count == 0))
        story.Phrases = SplitPhrases(story.Narration);

    edition.IntroPhrases = SplitPhrases(edition.Intro);
    edition.ConclusionPhrases = SplitPhrases(edition.Conclusion);
    WriteEdition(editionPath, edition);
    Console.WriteLine($"Script written for {edition.Stories.Count} story(s).");
}

static async Task VoiceAsync(string editionPath)
{
    var edition = ReadEdition(editionPath);
    var openAiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    var key = Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY");
    if (string.IsNullOrWhiteSpace(key))
    {
        if (string.IsNullOrWhiteSpace(openAiKey))
            throw new InvalidOperationException("ELEVENLABS_API_KEY or OPENAI_API_KEY is required for the French voice.");
        await SpeakEditionWithOpenAiAsync(edition, editionPath, openAiKey);
        return;
    }

    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
    http.DefaultRequestHeaders.Add("xi-api-key", key);
    var voiceId = Environment.GetEnvironmentVariable("ELEVENLABS_VOICE_ID");
    if (string.IsNullOrWhiteSpace(voiceId))
        voiceId = await ChooseFrenchFemaleVoiceAsync(http);

    var directory = Path.Combine(Path.GetDirectoryName(editionPath)!, "audio");
    Directory.CreateDirectory(directory);
    edition.VoiceId = voiceId;

    var intro = await SpeakAsync(http, voiceId, directory, "intro", edition.Intro);
    edition.IntroAudio = intro.Relative;
    edition.IntroDurationSeconds = intro.Seconds;
    foreach (var story in edition.Stories)
    {
        var spoken = await SpeakAsync(http, voiceId, directory, story.Id.ToString("N"), story.Narration);
        story.Audio = spoken.Relative;
        story.DurationSeconds = spoken.Seconds;
    }

    var outro = await SpeakAsync(http, voiceId, directory, "outro", edition.Conclusion);
    edition.OutroAudio = outro.Relative;
    edition.OutroDurationSeconds = outro.Seconds;
    WriteEdition(editionPath, edition);
    Console.WriteLine($"Voice {voiceId} written beside the edition.");
}

static async Task SpeakEditionWithOpenAiAsync(EditionFile edition, string editionPath, string key)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    var directory = Path.Combine(Path.GetDirectoryName(editionPath)!, "audio");
    Directory.CreateDirectory(directory);
    edition.VoiceId = "openai-coral";

    var intro = await SpeakOpenAiAsync(http, directory, "intro", edition.Intro);
    edition.IntroAudio = intro.Relative;
    edition.IntroDurationSeconds = intro.Seconds;
    foreach (var story in edition.Stories)
    {
        var spoken = await SpeakOpenAiAsync(http, directory, story.Id.ToString("N"), story.Narration);
        story.Audio = spoken.Relative;
        story.DurationSeconds = spoken.Seconds;
    }

    var outro = await SpeakOpenAiAsync(http, directory, "outro", edition.Conclusion);
    edition.OutroAudio = outro.Relative;
    edition.OutroDurationSeconds = outro.Seconds;
    WriteEdition(editionPath, edition);
    Console.WriteLine("French news voice written beside the edition.");
}

static async Task<(string Relative, double Seconds)> SpeakOpenAiAsync(
    HttpClient http,
    string directory,
    string name,
    string text)
{
    var body = JsonSerializer.Serialize(new
    {
        model = "gpt-4o-mini-tts",
        voice = "coral",
        input = text,
        instructions = "Voix de femme, journaliste de télévision française. Débit posé, clair, phrases nettes, sans sourire commercial et sans imiter une personne réelle.",
        response_format = "mp3",
    });
    using var response = await http.PostAsync(
        "https://api.openai.com/v1/audio/speech",
        new StringContent(body, Encoding.UTF8, "application/json"));
    if (!response.IsSuccessStatusCode)
        throw new InvalidOperationException($"OpenAI speech failed for {name} ({(int)response.StatusCode}).");

    var path = Path.Combine(directory, $"{name}.mp3");
    await using (var file = File.Create(path))
        await response.Content.CopyToAsync(file);
    return ($"audio/{name}.mp3", ProbeDuration(path));
}

static async Task<(string Relative, double Seconds)> SpeakAsync(
    HttpClient http,
    string voiceId,
    string directory,
    string name,
    string text)
{
    var body = JsonSerializer.Serialize(new
    {
        text,
        model_id = "eleven_multilingual_v2",
        voice_settings = new { stability = 0.45, similarity_boost = 0.8, style = 0.25, use_speaker_boost = true },
    });
    using var response = await http.PostAsync(
        $"https://api.elevenlabs.io/v1/text-to-speech/{voiceId}",
        new StringContent(body, Encoding.UTF8, "application/json"));
    if (!response.IsSuccessStatusCode)
        throw new InvalidOperationException($"ElevenLabs failed for {name} ({(int)response.StatusCode}).");

    var path = Path.Combine(directory, $"{name}.mp3");
    await using (var file = File.Create(path))
        await response.Content.CopyToAsync(file);
    return ($"audio/{name}.mp3", ProbeDuration(path));
}

static async Task<string> ChooseFrenchFemaleVoiceAsync(HttpClient http)
{
    using var response = await http.GetAsync("https://api.elevenlabs.io/v1/voices");
    if (!response.IsSuccessStatusCode)
        throw new InvalidOperationException($"ElevenLabs voices failed ({(int)response.StatusCode}).");

    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    string? fallback = null;
    foreach (var voice in doc.RootElement.GetProperty("voices").EnumerateArray())
    {
        var name = voice.GetProperty("name").GetString() ?? "";
        var id = voice.GetProperty("voice_id").GetString();
        if (string.IsNullOrWhiteSpace(id))
            continue;

        var labels = voice.TryGetProperty("labels", out var labelNode) ? labelNode.ToString() : "";
        var french = labels.Contains("fr", StringComparison.OrdinalIgnoreCase)
            || name.Contains("French", StringComparison.OrdinalIgnoreCase);
        var female = labels.Contains("female", StringComparison.OrdinalIgnoreCase);
        if (name.Equals("Charlotte", StringComparison.OrdinalIgnoreCase) && french)
            return id;
        if (fallback is null && french && female)
            fallback = id;
    }

    return fallback ?? throw new InvalidOperationException("No French female ElevenLabs voice is available on this account.");
}

static async Task PrepAsync(string editionPath)
{
    var edition = ReadEdition(editionPath);
    var root = Path.GetDirectoryName(editionPath)!;
    var clips = Path.Combine(root, "clips");
    Directory.CreateDirectory(clips);
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    var index = 0;
    foreach (var story in edition.Stories)
    {
        var seconds = story.DurationSeconds > 0 ? story.DurationSeconds : GuessDuration(story.Narration);
        story.DurationSeconds = seconds;
        var source = Path.Combine(clips, $"{story.Id:N}-source.mp4");
        var cut = Path.Combine(clips, $"{story.Id:N}.mp4");
        if (!File.Exists(source) || new FileInfo(source).Length < 1000)
            await DownloadAsync(http, story.VideoUrl, source);
        CutClip(source, cut, seconds);
        story.Clip = $"clips/{story.Id:N}.mp4";
        if (story.Phrases.Count == 0)
            story.Phrases = SplitPhrases(story.Narration);
        index++;
    }

    if (edition.IntroDurationSeconds <= 0)
        edition.IntroDurationSeconds = edition.Stories.Count == 0 ? 3 : GuessDuration(edition.Intro);
    if (edition.OutroDurationSeconds <= 0)
        edition.OutroDurationSeconds = GuessDuration(edition.Conclusion);
    if (edition.IntroPhrases.Count == 0)
        edition.IntroPhrases = SplitPhrases(edition.Intro);
    if (edition.ConclusionPhrases.Count == 0)
        edition.ConclusionPhrases = SplitPhrases(edition.Conclusion);
    WriteEdition(editionPath, edition);
    Console.WriteLine($"Prepared {index} clip(s).");
}

static async Task DownloadAsync(HttpClient http, string url, string path)
{
    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
    response.EnsureSuccessStatusCode();
    var type = response.Content.Headers.ContentType?.MediaType ?? "";
    if (type.Contains("html", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"The stored video did not download ({url}).");

    await using var remote = await response.Content.ReadAsStreamAsync();
    await using var file = File.Create(path);
    var buffer = new byte[81920];
    long total = 0;
    while (true)
    {
        var read = await remote.ReadAsync(buffer);
        if (read == 0)
            break;
        total += read;
        if (total > 40 * 1024 * 1024)
            throw new InvalidOperationException("A source clip is larger than 40 MB.");
        await file.WriteAsync(buffer.AsMemory(0, read));
    }
}

static void CutClip(string source, string destination, double seconds)
{
    var length = seconds.ToString("0.###", CultureInfo.InvariantCulture);
    var arguments = $"-y -stream_loop -1 -i \"{source}\" -ss 0.8 -t {length} -an -vf \"scale=720:1280:force_original_aspect_ratio=increase,crop=720:1280,fps=30\" -c:v libx264 -pix_fmt yuv420p -movflags +faststart \"{destination}\"";
    Run("ffmpeg", arguments);
}

static double ProbeDuration(string path)
{
    var info = new ProcessStartInfo("ffprobe", $"-v error -show_entries format=duration -of default=nw=1:nk=1 \"{path}\"")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    using var process = Process.Start(info) ?? throw new InvalidOperationException("ffprobe did not start.");
    var text = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
        ? Math.Max(1, seconds)
        : GuessDuration("");
}

static void Run(string file, string arguments)
{
    var info = new ProcessStartInfo(file, arguments)
    {
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    using var process = Process.Start(info) ?? throw new InvalidOperationException($"{file} did not start.");
    var error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"{file} failed. {Trim(error, 400)}");
}

static double GuessDuration(string text)
{
    var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    return Math.Clamp(words / 2.15, 3, 16);
}

static List<string> SplitPhrases(string text)
{
    var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    var phrases = new List<string>();
    for (var index = 0; index < words.Length; index += 7)
        phrases.Add(string.Join(' ', words.Skip(index).Take(7)));
    return phrases.Count == 0 ? [text] : phrases;
}

static string? PlayUrl(JsonElement item)
{
    if (!item.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array)
        return null;

    foreach (var entry in media.EnumerateArray())
    {
        var play = ReadString(entry, "playUrl");
        if (ExpressEditionSelector.IsHostedVideo(play))
            return play;
    }

    return null;
}

static string AbsoluteVideo(string url)
{
    if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        return url;

    var path = url.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
        ? url["/api".Length..]
        : url;
    return "https://kinoiserie.com/api/proxy" + path;
}

static string? ReadString(JsonElement item, string name) =>
    item.ValueKind == JsonValueKind.Object
    && item.TryGetProperty(name, out var value)
    && value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

static long ReadLong(JsonElement item, string name)
{
    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(name, out var value))
        return 0;
    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        return number;
    return 0;
}

static int ReadInt(JsonElement item, string name)
{
    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(name, out var value))
        return 0;
    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        return number;
    return 0;
}

static DateTime? ReadDate(JsonElement item, string name)
{
    var text = ReadString(item, name);
    if (string.IsNullOrWhiteSpace(text))
        return null;
    if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        return null;
    return parsed.Kind == DateTimeKind.Unspecified
        ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
        : parsed.ToUniversalTime();
}

static EditionFile ReadEdition(string path) =>
    JsonSerializer.Deserialize<EditionFile>(File.ReadAllText(path), EditionJson.Options)
    ?? throw new InvalidOperationException("The edition file is empty.");

static void WriteEdition(string path, EditionFile edition)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, JsonSerializer.Serialize(edition, EditionJson.Options));
}

static string? Arg(string[] source, string name)
{
    var index = Array.IndexOf(source, name);
    return index >= 0 && index + 1 < source.Length ? source[index + 1] : null;
}

static string Trim(string value, int max) => value.Length <= max ? value : value[..max];

static class EditionJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}

sealed class EditionFile
{
    public string Product { get; set; } = "express";
    public string Language { get; set; } = "fr";
    public bool PrivateReview { get; set; } = true;
    public int WindowHours { get; set; }
    public bool Widened { get; set; }
    public DateTime GeneratedAt { get; set; }
    public string Intro { get; set; } = "";
    public string Conclusion { get; set; } = "";
    public List<string> IntroPhrases { get; set; } = [];
    public List<string> ConclusionPhrases { get; set; } = [];
    public string? VoiceId { get; set; }
    public string? IntroAudio { get; set; }
    public string? OutroAudio { get; set; }
    public double IntroDurationSeconds { get; set; }
    public double OutroDurationSeconds { get; set; }
    public List<StoryFile> Stories { get; set; } = [];
}

sealed class StoryFile
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public string CategoryLabel { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Narration { get; set; } = "";
    public string SourceBody { get; set; } = "";
    public List<string> Phrases { get; set; } = [];
    public string Author { get; set; } = "";
    public string Credit { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string VideoUrl { get; set; } = "";
    public string? Clip { get; set; }
    public DateTime? ArrivedAt { get; set; }
    public long SourceViews { get; set; }
    public int SourceEngagement { get; set; }
    public string? Audio { get; set; }
    public double DurationSeconds { get; set; }
    public double OriginalSeconds { get; set; }
    public string? OriginalClip { get; set; }
}

sealed class DraftPost
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Author { get; set; }
    public string VideoUrl { get; set; } = "";
    public string? SourceUrl { get; set; }
}
