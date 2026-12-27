using System.Windows.Controls;
using System.Windows.Input;

namespace Hawwel;

/// <summary>
/// تحديد آخر كلمة (أو السطر) قبل المؤشر في البرنامج اللي قدام. حساب الكلمة نفسها في Core/LastWord.cs.
/// بنجرّب UI Automation الأول (بيقرا الكلام ويحدده من غير زراير)، ولو البرنامج مش بيدعمه بنحدد بالكيبورد
/// (Ctrl+Shift+سهم) زي ما المستخدم كان هيعمل.
/// </summary>
public static partial class LastWord
{
    /// <summary>
    /// Text: الكلام اللي هيتحوّل. Before: كلام اتحدد قبله غصب عننا وهيرجع زي ما هو.
    /// Undo: بيشيل التحديد لو طلع مفيش حاجة تتغيّر.
    /// </summary>
    internal sealed record Selection(string Before, string Text, Func<Task> Undo);

    /// <summary>copy: بينسخ الكلام المحدد ويرجّعه (null لو مفيش). بيرجّع null لو مفيش كلمة أو مش آمن نحدد هنا.</summary>
    internal static async Task<Selection?> SelectAsync(Scope scope, string? process, bool ownApp, Func<Task<string?>> copy)
    {
        if (ownApp) return SelectInOwnBox(scope);
        // خانات الباسورد: ما نلمسهاش خالص
        if (Native.WindowFieldKind(Native.FocusedWindow()) == FieldKind.Password) return null;

        var cancel = new CancellationTokenSource();
        var ask = Task.Run(() =>
        {
            var found = FocusedField.Get(process);
            return (Field: found, Text: found?.SelectBeforeCaret(scope, cancel.Token));
        });
        if (await Task.WhenAny(ask, Task.Delay(800)) != ask)
        {
            cancel.Cancel(); // البرنامج معلّق: ما نحددش حاجة بعد ما المستخدم كمّل شغله
            return null;
        }

        var (field, selected) = await ask;
        if (selected == "") return null;
        if (selected != null)
        {
            Task Undo() => Task.Run(() => field!.CollapseSelection());
            await Task.Delay(50);
            var text = await copy();
            if (text == null) { await Undo(); return null; }
            if (scope == Scope.Line) return new Selection("", text, Undo);
            var (before, word) = Split(text);
            if (word.Length > 0) return new Selection(before, word, Undo);
            await Undo();
            return null;
        }

        bool allowed = field?.CanSelectWithKeys ?? FieldRules.CanSelectWithKeys("", process);
        if (!allowed) return null;
        return scope == Scope.Line ? await SelectLineWithKeys(copy) : await SelectWordWithKeys(copy);
    }

    // ---- كارت "جرّب هنا" (جوّه حوّل نفسه) ----

    private static Selection? SelectInOwnBox(Scope scope)
    {
        if (Keyboard.FocusedElement is not TextBox box) return null;
        int caret = box.SelectionStart, n = LengthOf(scope, box.Text[..caret]);
        if (n == 0) return null;
        box.Select(caret - n, n);
        return new Selection("", box.SelectedText, () => { box.Select(caret, 0); return Task.CompletedTask; });
    }

    // ---- الكيبورد ----

    private static async Task<Selection?> SelectLineWithKeys(Func<Task<string?>> copy)
    {
        Native.Press(Native.VK_HOME, Native.VK_SHIFT);
        await Task.Delay(60);
        var text = await copy();
        if (text == null) return null;
        // السهم بيرجّع المؤشر لآخر الكلام: يمين في السطر الإنجليزي، وشمال في العربي
        ushort end = LayoutConverter.IsToArabic(text) ? Native.VK_RIGHT : Native.VK_LEFT;
        return new Selection("", text, () => { Native.Press(end); return Task.CompletedTask; });
    }

    private static async Task<Selection?> SelectWordWithKeys(Func<Task<string?>> copy)
    {
        static ushort Arrow(bool left) => left ? Native.VK_LEFT : Native.VK_RIGHT;
        async Task<string?> Extend(bool left)
        {
            Native.Press(Arrow(left), Native.VK_CONTROL, Native.VK_SHIFT);
            await Task.Delay(60);
            return await copy();
        }
        Task Collapse(bool left)
        {
            Native.Press(Arrow(left));
            return Task.Delay(30);
        }
        return await FindWordWithKeys(Extend, Collapse) is { } found
            ? new Selection(found.Before, found.Word, () => Collapse(found.CollapseLeft)) : null;
    }
}
