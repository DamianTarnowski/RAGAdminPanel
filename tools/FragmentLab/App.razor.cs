using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using RAGAdminPanel.Fragments;
using RAGAdminPanel.Services;

namespace FragmentLab;

public partial class App : IDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;

    private const int MaxText = 60_000;
    private const int MaxBytes = 192 * 1024;
    private readonly CancellationTokenSource lifetime = new();
    private string text = string.Empty, draft = string.Empty;
    private string? fileName, fileProblem, feedback, focusTarget;
    private int limit = 216, overlap = 36, index, inputVersion;
    private bool english, natural = true, sample = true, editing, reading, reveal, setLanguage;
    private SplitRefusal? refusal;
    private IReadOnlyList<Passage> parts = [];
    private Passage Current => parts[index];
    private int Minimum => natural ? Math.Max(1, (limit - overlap) / 3) : 0;
    private int MaxOverlap => Math.Min(160, limit / 2);
    private int Repeated => parts.Sum(part => part.Overlap);
    private string T(string pl, string en) => english ? en : pl;
    private string Name => sample ? T("Nad rozlewiskiem", "By the backwater") : fileName ?? T("Własny tekst", "Your text");
    private static string Number(int n) => n.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '\u202f');

    protected override void OnInitialized()
    {
        english = new Uri(Navigation.Uri).Query.TrimStart('?').Split('&').Contains("lang=en");
        setLanguage = true;
        UseSample();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (setLanguage)
            {
                setLanguage = false;
                await JS.InvokeVoidAsync("paper.language", english ? "en" : "pl");
            }
            if (focusTarget is { } target)
            {
                focusTarget = null;
                await JS.InvokeVoidAsync("paper.focus", target);
            }
            if (reveal && !editing && parts.Count > 0)
            {
                reveal = false;
                await JS.InvokeVoidAsync("paper.reveal");
            }
        }
        catch (JSException)
        {
            // The complete source, ranges and controls remain available without scrolling helpers.
        }
    }

    private void Language(bool en)
    {
        if (en == english) return;
        english = en;
        setLanguage = true;
        feedback = fileProblem = null;
        if (sample)
        {
            text = Samples.Text(english);
            Recalculate();
        }
    }

    private void UseSample()
    {
        sample = true;
        fileName = fileProblem = null;
        text = Samples.Text(english);
        editing = false;
        index = 1;
        Recalculate();
    }

    private void BeginEdit()
    {
        draft = text;
        editing = true;
        focusTarget = "draft";
        feedback = fileProblem = null;
    }

    private void CancelEdit()
    {
        editing = false;
        focusTarget = "edit-source";
        reveal = true;
    }

    private void Restore()
    {
        UseSample();
        focusTarget = "edit-source";
    }

    private void Apply()
    {
        if (string.IsNullOrWhiteSpace(draft) || draft.Length > MaxText) return;
        text = draft;
        focusTarget = "edit-source";
        fileName = null;
        sample = editing = false;
        index = 0;
        Recalculate();
    }

    private void EditKey(KeyboardEventArgs ev)
    {
        if (ev.Key == "Escape") CancelEdit();
        if (ev.Key == "Enter" && (ev.CtrlKey || ev.MetaKey)) Apply();
    }

    private async Task LoadAsync(InputFileChangeEventArgs selection)
    {
        if (reading) return;
        feedback = fileProblem = null;
        if (selection.FileCount != 1 || selection.File.Size is <= 0 or > MaxBytes ||
            Path.GetExtension(selection.File.Name).ToLowerInvariant() is not (".txt" or ".md"))
        {
            inputVersion++;
            focusTarget = "file";
            fileProblem = T("Wybierz jeden niepusty plik TXT lub MD do 192 KiB.",
                "Choose one non-empty TXT or MD file up to 192 KiB.");
            return;
        }
        reading = true;
        try
        {
            await using var stream = selection.File.OpenReadStream(MaxBytes, lifetime.Token);
            using var reader = new StreamReader(stream, new UTF8Encoding(true, true), detectEncodingFromByteOrderMarks: false);
            var contents = await reader.ReadToEndAsync(lifetime.Token);
            if (contents.Length > MaxText || string.IsNullOrWhiteSpace(contents))
            {
                fileProblem = T("Wybierz plik z tekstem o długości do 60 000 jednostek UTF-16.",
                    "Choose a file containing up to 60,000 UTF-16 units of text.");
                return;
            }
            text = contents;
            fileName = selection.File.Name;
            sample = editing = false;
            index = 0;
            Recalculate();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is JSException or IOException or DecoderFallbackException)
        {
            fileProblem = T("Nie udało się odczytać pliku. Zapisz go w UTF-8 i spróbuj ponownie.",
                "Could not read the file. Save it as UTF-8 and try again.");
        }
        finally { reading = false; inputVersion++; focusTarget = "file"; }
    }

    private void SetMode(bool preferNatural)
    {
        natural = preferNatural;
        Recalculate();
    }

    private void SetLimit(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out int value)) limit = Math.Clamp(value, 32, 768);
        overlap = Math.Min(overlap, MaxOverlap);
        Recalculate();
    }

    private void SetOverlap(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out int value)) overlap = Math.Clamp(value, 0, MaxOverlap);
        Recalculate();
    }

    private void Recalculate()
    {
        feedback = null;
        var outcome = PassageSplitter.Split(text, limit, Minimum, overlap, natural);
        refusal = outcome is SplitRefusal problem ? problem : null;
        parts = outcome is PassageList list ? list.Items : [];
        index = Math.Clamp(index, 0, Math.Max(0, parts.Count - 1));
        reveal = true;
    }

    private void Select(int position)
    {
        index = Math.Clamp(position, 0, parts.Count - 1);
        feedback = null;
        reveal = true;
    }

    private void Jump(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out int number)) Select(number - 1);
    }

    private IEnumerable<int> Window()
    {
        int count = Math.Min(8, parts.Count);
        return Enumerable.Range(Math.Clamp(index - 3, 0, parts.Count - count), count);
    }

    private string Reason(ChunkBoundaryType type) => type switch
    {
        ChunkBoundaryType.Section => T("początek sekcji", "next section"),
        ChunkBoundaryType.Paragraph => T("koniec akapitu", "paragraph break"),
        ChunkBoundaryType.Sentence => T("koniec zdania", "sentence end"),
        ChunkBoundaryType.Word => T("koniec słowa", "word break"),
        ChunkBoundaryType.Document => T("koniec tekstu", "end of text"),
        _ => T("limit długości", "length limit")
    };

    private async Task CopyAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("paper.copy", text[Current.Range]);
            feedback = T("Skopiowano fragment.", "Passage copied.");
        }
        catch (JSException)
        {
            feedback = T("Zaznacz tekst fragmentu i skopiuj go ręcznie.", "Select the passage and copy it manually.");
        }
    }

    private async Task DownloadAsync()
    {
        if (parts.Count == 0 || editing || reading) return;
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new() { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("unit", "UTF-16");
            json.WriteString("end", "exclusive");
            json.WriteString("source", text);
            json.WriteNumber("maximum", limit);
            json.WriteNumber("minimum", Minimum);
            json.WriteNumber("overlap", overlap);
            json.WriteBoolean("preferBoundaries", natural);
            json.WriteStartArray("passages");
            foreach (var part in parts)
            {
                json.WriteStartObject();
                json.WriteNumber("start", part.Start);
                json.WriteNumber("end", part.End);
                json.WriteNumber("overlap", part.Overlap);
                json.WriteNumber("newUnits", part.NewUnits);
                json.WriteString("boundary", part.Boundary.ToString());
                json.WriteString("text", text.AsSpan(part.Range));
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        try
        {
            await JS.InvokeVoidAsync("paper.download", buffer.ToArray());
            feedback = T("Przygotowano plik JSON.", "JSON file prepared.");
        }
        catch (JSException)
        {
            feedback = T("Przeglądarka zablokowała pobieranie.", "The browser blocked the download.");
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
