using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Hawwel;

/// <summary>
/// الخانة اللي عليها الكيبورد، عن طريق UI Automation (بديل Accessibility بتاع الماك).
/// كل حاجة هنا ممكن تستنى البرنامج التاني، فما تتناداش أبداً من thread الكيبورد ولا من الواجهة.
/// </summary>
internal sealed class FocusedField
{
    private readonly TextPattern? _text;

    public FieldKind Kind { get; }
    /// <summary>ينفع نحدد الكلام بالزراير لو البرنامج مش بيدعم التحديد بـ UI Automation؟</summary>
    public bool CanSelectWithKeys { get; }

    private FocusedField(TextPattern? text, FieldKind kind, bool canSelectWithKeys)
    {
        _text = text;
        Kind = kind;
        CanSelectWithKeys = canSelectWithKeys;
    }

    /// <summary>null لو البرنامج مش بيدعم UI Automation</summary>
    public static FocusedField? Get(string? process)
    {
        try
        {
            var request = new CacheRequest { AutomationElementMode = AutomationElementMode.Full };
            request.Add(AutomationElement.IsPasswordProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.FrameworkIdProperty);
            request.Add(TextPattern.Pattern);
            AutomationElement element;
            using (request.Activate()) element = AutomationElement.FocusedElement;
            if (element == null) return null;

            var text = element.TryGetCachedPattern(TextPattern.Pattern, out var pattern) ? pattern as TextPattern : null;
            var info = element.Cached;
            // "ControlType.Edit" ← "Edit"
            var type = info.ControlType?.ProgrammaticName is { } name ? name[(name.LastIndexOf('.') + 1)..] : "";
            var kind = FieldRules.Classify(info.IsPassword, type, info.FrameworkId ?? "", text != null, process);
            return new FocusedField(text, kind, kind != FieldKind.Password && FieldRules.CanSelectWithKeys(type, process));
        }
        catch { return null; } // البرنامج قفل، أو ما ردّش
    }

    /// <summary>
    /// الكلام اللي قبل المؤشر (أو قبل الكلام المحدد). null لو البرنامج مش بيقول.
    /// </summary>
    public string? TextBeforeCaret(int maxLength) => Before(maxLength)?.Text;

    private (TextPatternRange Caret, string Text)? Before(int maxLength)
    {
        if (_text == null || Kind == FieldKind.Password) return null;
        try
        {
            var selection = _text.GetSelection();
            if (selection.Length == 0) return null;
            var caret = selection[0].Clone();
            caret.MoveEndpointByRange(TextPatternRangeEndpoint.End, caret, TextPatternRangeEndpoint.Start);

            var before = caret.Clone();
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -maxLength);
            // المتصفحات: الرجوع لورا ممكن يعدّي أول الخانة وياخد من كلام الصفحة نفسها
            var field = _text.DocumentRange;
            if (before.CompareEndpoints(TextPatternRangeEndpoint.Start, field, TextPatternRangeEndpoint.Start) < 0)
                before.MoveEndpointByRange(TextPatternRangeEndpoint.Start, field, TextPatternRangeEndpoint.Start);
            return (caret, before.GetText(-1));
        }
        catch { return null; }
    }

    /// <summary>
    /// بيحدد آخر كلمة أو السطر لحد المؤشر.
    /// بيرجّع null لو البرنامج مش بيدعم ده (نجرب بالكيبورد)، وفاضي لو مفيش حاجة تتحدد.
    /// </summary>
    public string? SelectBeforeCaret(LastWord.Scope scope, CancellationToken cancelled)
    {
        try
        {
            if (Kind == FieldKind.Password) return "";
            // فيه كلام محدد بس ما اتنسخش: ما نغيّرش اللي المستخدم محدده
            if (_text != null && _text.GetSelection() is { Length: > 0 } now && now[0].GetText(1).Length > 0) return "";

            if (Before(scope == LastWord.Scope.Word ? 200 : 4000) is not { } found) return null;
            // فاضي: المؤشر في الأول، أو البرنامج مش بيقول الحقيقة (Google Docs)
            if (found.Text.Length == 0) return null;
            int length = LastWord.LengthOf(scope, found.Text);
            if (length == 0) return "";
            var wanted = found.Text[^length..];

            // "حرف" عند كل برنامج ممكن يبقى حاجة مختلفة (سطر جديد، حرف وعليه تشكيل)، فبنتأكد بالكلام نفسه
            var range = found.Caret.Clone();
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -length);
            for (int i = 0; i < 40 && range.GetText(-1).Length > length; i++)
                range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 1);
            if (range.GetText(-1) != wanted || cancelled.IsCancellationRequested) return null;
            range.Select();
            return wanted;
        }
        catch { return null; }
    }

    /// <summary>بيشيل التحديد ويرجّع المؤشر لآخره (لو حددنا كلام وطلع مش محتاج يتغيّر)</summary>
    public bool CollapseSelection()
    {
        try
        {
            var selection = _text?.GetSelection();
            if (selection is not { Length: > 0 }) return false;
            var end = selection[0].Clone();
            end.MoveEndpointByRange(TextPatternRangeEndpoint.Start, end, TextPatternRangeEndpoint.End);
            end.Select();
            return true;
        }
        catch { return false; }
    }
}

/// <summary>
/// سؤال عن الخانة في الخلفية مع أول حرف في الكلمة (هي باسورد؟ وإيه اللي مكتوب قبل المؤشر؟)،
/// علشان الرد يكون جاهز لما الكلمة تخلص.
/// </summary>
internal sealed class FieldProbe
{
    private static readonly System.Collections.Concurrent.BlockingCollection<Action> Queue = new();
    private static int _busy;
    private static Thread? _thread;

    private readonly object _lock = new();
    private bool _done;
    private FieldKind _kind;
    private string? _textBefore;

    private FieldProbe() { }

    /// <summary>
    /// null لو السؤال اللي قبله لسه مستني برنامج معلّق: ما نكوّمش أسئلة ورا بعض.
    /// known: ويندوز نفسه قال نوع الخانة (خانات Edit العادية). onDone: بيتنادى من thread تاني.
    /// </summary>
    public static FieldProbe? Start(string? process, FieldKind known, bool needsText, Action<FieldProbe> onDone)
    {
        var probe = new FieldProbe();
        if (known == FieldKind.Password || (known == FieldKind.Text && !needsText))
        {
            probe.Finish(known, null);
            return probe;
        }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
        if (_thread == null)
        {
            _thread = new Thread(() => { foreach (var work in Queue.GetConsumingEnumerable()) work(); })
                { IsBackground = true, Name = "Hawwel field" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
        if (known != FieldKind.Unknown) probe._kind = known; // لو البرنامج اتأخر، على الأقل عارفين النوع
        Queue.Add(() =>
        {
            var kind = known;
            string? text = null;
            try
            {
                var field = FocusedField.Get(process);
                // أي رد بيقول باسورد بيكسب
                if (field != null && (known == FieldKind.Unknown || field.Kind == FieldKind.Password)) kind = field.Kind;
                if (kind == FieldKind.Text && needsText) text = field?.TextBeforeCaret(200);
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
                probe.Finish(kind, text);
                onDone(probe);
            }
        });
        return probe;
    }

    private void Finish(FieldKind kind, string? text)
    {
        lock (_lock)
        {
            _kind = kind;
            _textBefore = text;
            _done = true;
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>الرد اللي عندنا دلوقتي، من غير انتظار</summary>
    public FieldKind Kind { get { lock (_lock) return _kind; } }

    /// <summary>بيستنى الرد لحد المهلة بالكتير</summary>
    public (FieldKind Kind, string? TextBefore) Result(TimeSpan patience)
    {
        lock (_lock)
        {
            long deadline = Environment.TickCount64 + (long)patience.TotalMilliseconds;
            while (!_done)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0 || !Monitor.Wait(_lock, (int)left)) break;
            }
            return (_kind, _textBefore);
        }
    }
}
