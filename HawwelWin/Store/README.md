# نسخة مايكروسوفت ستور

- الاسم المحجوز: `Hawwel | حوّل` (Store ID: `9NB1PKZTNGT7`)
- الاسم محجوز من 27 ديسمبر 2026. لازم أول رفعة تتبعت قبل 27 مارس 2027، وإلا الحجز بيضيع.
- الصفحة بعد النشر: https://apps.microsoft.com/detail/9NB1PKZTNGT7

## الفرق عن نسخة GitHub

نفس الكود، بس بيتبني بـ `-p:Store=true`:

- التحديثات من الستور، ومفيش أي اتصال بـ GitHub.
- "شغّل Hawwel مع بداية الجهاز" بيستخدم StartupTask بتاع ويندوز بدل الـ registry (`LoginItem.cs`).
- لو فتحته من قايمة Start النافذة بتظهر، ولو ويندوز فتحه مع بداية الجهاز بيبدأ مخفي جنب الساعة.

## البناء

GitHub Actions بيبنيه مع كل تعديل على `HawwelWin` (job اسمه `store` في `windows.yml`)، وبيطلّع 3 ملفات:

| الملف | فايدته |
|---|---|
| `Hawwel-Store` | ملف `Hawwel-Store.msix` اللي بيترفع في Partner Center. مش بيتسطّب بإيدك، لأن الستور هو اللي بيوقّعه. |
| `Hawwel-Store-Test` | نسخة للتجربة على جهازك: فك الضغط وشغّل `Install-Test.cmd`. محتاج Developer Mode مفتوح، وشيل نسخة GitHub الأول. |
| `Hawwel-Store-Screenshots` | صور كل تبويب من التجربة التلقائية. |

قبل ما الملفات تطلع، `smoke-test.ps1` بيسطّب النسخة على جهاز GitHub ويحوّل كلام في Notepad (بالاختصار وتلقائي) ويصوّر الشاشات. لو حاجة وقعت، ملف الستور مش بيطلع.

رقم الإصدار بيتاخد من آخر tag اسمه `win-v*`. لازم كل رفعة على الستور تبقى برقم أكبر من اللي قبلها.

---

# نصوص صفحة الستور

الستور مش بيقبل لينكات ولا HTML في الوصف.

## English (United States)

**Short description**

Typed in the wrong keyboard layout? Press one shortcut and Hawwel fixes the text in place, between Arabic and English, in any app.

**Description**

Typed a whole sentence and then noticed the keyboard was on the wrong language? Don't delete it. Select the text, press Ctrl + Alt + K, and Hawwel turns it into what you meant, right where you wrote it.

lvpfh becomes مرحبا
اثممخ becomes hello

HOW IT WORKS
1. Select the text, or leave nothing selected to fix the last word.
2. Press Ctrl + Alt + K. You can change the shortcut.
3. The text is fixed, and the keyboard switches to the right language so you can keep typing.

BETA FEATURES
• Automatic conversion as you type. Type a word in the wrong layout, press Space or Enter, and Hawwel fixes it. It is off until you turn it on in Settings. If it changes a word you meant, press your shortcut right away and Hawwel will remember.
• Fix mixed text. Select a sentence and press Ctrl + Alt + Shift + K. Only the words typed in the wrong layout are converted.
Beta features can make mistakes. Automatic conversion stays off in password fields, terminals and code editors.

PRIVATE
Everything happens on your PC. There are no accounts, no ads and no tracking, and this version never connects to the internet. What you type is not saved, except the words you told Hawwel not to convert, and those stay on your PC.

GOOD TO KNOW
• Hawwel stays next to the clock after you close its window.
• You need an English (US) keyboard and an Arabic keyboard added in Windows.
• It does not work inside apps that run as administrator.
• If you already have the version from our website, uninstall it before installing this one.

Hawwel is free and open source. The app is in Arabic and English.

**Product features** (كل سطر في خانة)

- Fix text typed in the wrong layout, Arabic to English and English to Arabic
- One shortcut in browsers, Word, chat apps and more
- Convert the last word without selecting it
- Automatic conversion as you type (Beta)
- Fix only the wrong words in a mixed sentence (Beta)
- Switches the keyboard to the right language after converting
- Choose your own shortcuts
- Works offline, with nothing you type sent anywhere
- Light and dark modes, in Arabic and English

**Search terms**

- arabic keyboard
- keyboard layout
- wrong keyboard
- arabic english
- text converter
- keyboard language
- hawwel

**What's new in this version**

First release on the Microsoft Store.

## Arabic

**Short description**

كتبت بالكيبورد الغلط؟ اضغط اختصار واحد وحوّل يصلّح الكلام مكانه، بين العربي والإنجليزي، في أي برنامج.

**Description**

كتبت جملة كاملة وبعدين اكتشفت إن الكيبورد كان على اللغة الغلط؟ متمسحهاش. حدد الكلام واضغط Ctrl + Alt + K، وحوّل يرجّعه زي ما كنت تقصد، في نفس مكانه.

lvpfh بتبقى مرحبا
اثممخ بتبقى hello

بيشتغل إزاي؟
1. حدد الكلام، أو سيبه من غير تحديد عشان يصلّح آخر كلمة.
2. اضغط Ctrl + Alt + K. تقدر تغيّر الاختصار.
3. الكلام بيتصلّح، والكيبورد بيقلب على اللغة الصح عشان تكمّل كتابة.

مميزات بيتا
• تحويل تلقائي وانت بتكتب. اكتب كلمة بالكيبورد الغلط ودوس مسافة أو Enter، وحوّل يصلّحها. الميزة مقفولة لحد ما تشغّلها من الإعدادات. ولو غيّر كلمة انت قاصدها، اضغط الاختصار على طول وحوّل هيفتكر.
• تصليح الكلام المخلوط. حدد الجملة واضغط Ctrl + Alt + Shift + K، والكلمات اللي اتكتبت بالكيبورد الغلط بس هي اللي تتحوّل.
مميزات البيتا ممكن تغلط. والتحويل التلقائي مش بيشتغل في خانات الباسورد والتيرمينال وبرامج الكود.

خصوصيتك
كل حاجة بتحصل على جهازك. مفيش حسابات ولا إعلانات ولا تتبّع، والنسخة دي مش بتتصل بالإنترنت خالص. الكلام اللي بتكتبه مش بيتحفظ، ما عدا الكلمات اللي قلت لحوّل ميحوّلهاش، ودي بتفضل على جهازك.

قبل ما تبدأ
• حوّل بيفضل شغّال جنب الساعة بعد ما تقفل النافذة.
• لازم يكون عندك كيبورد English (US) وكيبورد عربي مضافين في ويندوز.
• مش بيشتغل جوه البرامج المفتوحة كـ administrator.
• لو عندك النسخة اللي من موقعنا، شيلها قبل ما تسطّب دي.

حوّل مجاني ومفتوح المصدر، والبرنامج نفسه بالعربي والإنجليزي.

**Product features**

- بيصلّح الكلام المكتوب بالكيبورد الغلط، من عربي لإنجليزي والعكس
- اختصار واحد في المتصفح وWord وبرامج الشات وغيرها
- بيحوّل آخر كلمة من غير ما تحددها
- تحويل تلقائي وانت بتكتب (بيتا)
- بيصلّح الكلمات الغلط بس في الجملة المخلوطة (بيتا)
- بيقلب الكيبورد على اللغة الصح بعد التحويل
- اختار الاختصارات اللي تناسبك
- بيشتغل من غير إنترنت، ومفيش أي كلام بيتبعت لأي مكان
- وضع فاتح وداكن، بالعربي والإنجليزي

**Search terms**

- كيبورد عربي
- لغة الكيبورد
- تحويل الكتابة
- كيبورد غلط
- عربي انجليزي
- تعريب الكيبورد
- حول

**What's new in this version**

أول إصدار على مايكروسوفت ستور.

---

# باقي بيانات الرفع

| الخانة | القيمة |
|---|---|
| Category | Utilities & tools |
| Price | Free, all markets |
| Privacy policy | https://hawwelapp.vercel.app/en/privacy/ (للعربي: https://hawwelapp.vercel.app/privacy/) |
| Website | https://hawwelapp.vercel.app/en/ |
| Support contact | hawwelapp@gmail.com |
| Store logo 1:1 | `Listing-Logo-300.png` |
| Screenshots | صورة واحدة على الأقل لكل لغة، PNG بمقاس 1366×768 أو أكبر |

**Why does the app need runFullTrust?** (صفحة Submission options)

Hawwel is a WPF desktop app that corrects text typed with the wrong keyboard layout inside other applications. It needs runFullTrust to: (1) register global keyboard shortcuts, (2) copy the text the user selected in the active app and paste the corrected text back by simulating Ctrl+C and Ctrl+V, (3) switch the active input language after a conversion, and (4) only if the user turns on "Convert automatically as you type", which is off by default, read keystrokes through a low-level keyboard hook to detect a word typed in the wrong layout. These Win32 features are not available to a sandboxed app. Keystrokes are processed in memory, password fields are skipped, and nothing is sent over the network.

**Notes for certification**

No account or sign-in is needed.

Setup: add the English (US) and Arabic keyboards in Settings > Time & language > Language & region.

Test the main feature:
1. Open Hawwel. Its window appears, and it keeps running in the system tray after the window is closed.
2. Open Notepad and type: lvpfh
3. Select the text and press Ctrl+Alt+K. It becomes: مرحبا

Test automatic conversion (off by default):
1. In Hawwel, open Settings and turn on "Convert automatically as you type".
2. In Notepad, type lvpfh and press Space. The word becomes مرحبا.

To exit, right-click the Hawwel icon in the system tray and choose Quit. The app does not connect to the internet. Links in the About tab open in the default browser.
