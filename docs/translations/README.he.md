<div dir="rtl">

<div align="center">

# <img src="../../src/BetterClipboard.App/Assets/AppIcon.png" width="40" height="40" align="top" alt="הסמל של BetterClipboard"> BetterClipboard

[![CI](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml/badge.svg)](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Nucs/BetterClipboard?sort=semver)](https://github.com/Nucs/BetterClipboard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](../../LICENSE)
[![Docs](https://img.shields.io/badge/docs-nucs.github.io-6366F1)](https://nucs.github.io/BetterClipboard/)

[ENG](../../README.md) / [简体中文](README.zh-CN.md) / [Русский](README.ru.md) / [Español](README.es.md) / **עברית**

</div>

> זהו תרגום של ה-[README](../../README.md) באנגלית. הגרסה האנגלית עשויה להתעדכן לפני התרגום; כשהן שונות, הגרסה האנגלית קובעת.

<div align="center">

**היסטוריית הלוח של Win+V, כמו ש-Windows הייתה צריכה לספק מלכתחילה.** אותו קיצור מקשים, אותה חלונית ליד הסמן — אבל היא זוכרת הכול, שורדת הפעלות מחדש, מחפשת מיד ושומרת הכול מוצפן במחשב שלכם.

[התקנה](#install) · [תכונות](#features) · [שימוש](#use) · [תיעוד](https://nucs.github.io/BetterClipboard/) · [גרסאות](https://github.com/Nucs/BetterClipboard/releases/latest)

</div>

<p align="center">
  <img src="../images/hero.gif" width="760" alt="החלונית של BetterClipboard, שנפתחה עם Win+V, מתרחבת עד שכל הכרטיסיות נראות ומצטמצמת שוב. משמאל: עמודת הקבוצות. למעלה: לחצני הכותרת, תיבת החיפוש עם המתגים Aa,&rlm; W ו-.* והכרטיסיות: הכול, מוצמדים, טקסט, תמונות, קישורים, קבצים, ShareX, צילומי מסך, Notepad++&lrm;, הפעלה, Pwsh, Cmd, Claude, Codex ו-Everything. כרטיסים: שני פריטים מוצמדים, צילום מסך של כלי החיתוך, וטקסט וקישור שהועתקו ב-Google Chrome.">
</p>

<a id="features"></a>
## תכונות

- <a id="taking-over-winv"></a><a id="choosing-shortcuts"></a>**מחליפה את &lrm;<kbd>Win</kbd>+<kbd>V</kbd>&lrm;.** אותו קיצור מקשים פותח את החלונית מיד, ליד סמן הטקסט שלכם. הוסיפו קיצורים נוספים, כל מקש או צירוף, או השאירו את Win+V ל-Windows ובחרו קיצורים משלכם ([השתלטות על Win+V](https://nucs.github.io/BetterClipboard/docs/taking-over-winv.html), באנגלית).
- **זוכרת הכול, גם אחרי הפעלה מחדש.** &rlm;10,000 פריטים של עד 64 MB כל אחד כברירת מחדל, הכול ניתן לשינוי. Win+V שומר 25 פריטים של עד 4 MB, והפעלה מחדש מוחקת הכול חוץ מהמוצמדים.
- **כל סוג של העתקה**, עם האפליקציה והשעה על כל כרטיס. מה שמעתיקים שוב עולה לראש הרשימה במקום ליצור כפילות ([כרטיסיות](#tabs)):
  - **טקסט, קישורים וצבעים**, טקסט מעוצב ו-HTML.
  - <a id="text-previews"></a>**טקסטים ארוכים** במלואם: השאירו את העכבר על טקסט כדי לקרוא אותו, או לחצו &lrm;<kbd>F3</kbd>&lrm; לתצוגה שמציירת Markdown וצובעת קוד ([תצוגה מקדימה של טקסט](https://nucs.github.io/BetterClipboard/docs/text-previews.html), באנגלית).
  - <a id="pictures-and-their-files"></a>**תמונות** עם הצצה בגודל מלא ותצוגה עם זום. צילום מסך זוכר את הקובץ שלו, כדי להדביק אותו כקובץ או לפתוח את התיקייה שלו ([תמונות והקבצים שלהן](https://nucs.github.io/BetterClipboard/docs/pictures-and-their-files.html), באנגלית).
  - **קבצים** שהועתקו בסייר הקבצים, ו**נתיבים** שהועתקו כטקסט.
  - **ההיסטוריה של Windows עצמה**, כולל המוצמדים שלה, מיובאת בכל הפעלה. מה שאתם מוחקים כאן לא מיובא שוב.
  - **כרטיסיות לאפליקציות אחרות**, לכל אחת מתג משלה. BetterClipboard רק קורא את המקורות שלהן, והכרטיסייה של אפליקציה שאין לכם נשארת מוסתרת ([כרטיסיות לאפליקציות אחרות](#tabs-for-other-apps)):
    - &rlm;**ShareX** ו**צילומי מסך:** כל צילום מסך שהם שומרים, ברגע שהוא נשמר.
    - **Notepad++&lrm;:** הכרטיסיות "new" שלו שלא נשמרו, שמתעדכנות תוך כדי עריכה, וכל קובץ שאתם פותחים בו.
    - **הפעלה:** כל פקודת &lrm;<kbd>Win</kbd>+<kbd>R</kbd>&lrm;, גם אחרי שהרשימה של Windows, בת 26 הפקודות, שוכחת אותה.
    - **Pwsh** ו-**Cmd:** כל ההיסטוריה של PowerShell, והפקודות שהוקלדו בחלונות שורת הפקודה שלכם, שנשמרות גם אחרי שהחלון נסגר.
    - **Claude** ו-**Codex:** כל הנחיה שאתם שולחים ל-Claude Code ול-Codex, נשמרת לתמיד.
    - **Everything:** הקבצים שאתם פותחים מ-[Everything](https://www.voidtools.com/), להדבקה כקובץ או כנתיב.
- **חיפוש מיידי** בכל שפה, עם המתגים של VS Code: התאמת רישיות, מילה שלמה וביטוי רגולרי. ב-Win+V אין חיפוש.
- **נבנתה עבור המקלדת.** &lrm;<kbd>Enter</kbd>&lrm; מדביק באפליקציה שממנה הגעתם, &lrm;<kbd>Shift</kbd>+<kbd>Enter</kbd>&lrm; מדביק טקסט רגיל, ומקשי החצים עוברים בין הפריטים, הכרטיסיות והקבוצות שלכם ([שימוש](#use)).
- **הדבקה של פריט אחרי פריט.** הצמידו את החלונית והיא נשארת פתוחה: כל פריט שתלחצו עליו מודבק באפליקציה שבה הייתם לאחרונה ([שימוש](#use)).
- **חלונית שמתאימה לכם.** הזיזו אותה, שנו את גודלה, הציגו 1 עד 40 שורות מכל טקסט, סדרו מחדש או הסתירו את הכרטיסיות והלחצנים שלה; היא נפתחת בכרטיסייה שהשתמשתם בה לאחרונה ([כרטיסיות](#tabs)).
- <a id="groups"></a>**הצמדות וקבוצות.** הצמידו את מה שאתם משתמשים בו שוב ושוב, ואספו דברים לקבוצות עם סמלים משלכם. פריטים מוצמדים ומקובצים שורדים כל מגבלה ([קבוצות](https://nucs.github.io/BetterClipboard/docs/groups.html), באנגלית).
- <a id="how-it-works"></a>**צורכת מעט זיכרון.** אחרי כל שימוש היא משחררת את הזיכרון שכבר אינו נחוץ לה, ומשאירה מוכן רק את מה שה-Win+V הבא צריך ([איך זה עובד](https://nucs.github.io/BetterClipboard/docs/how-it-works.html), באנגלית).
- **העתקות מהירות.** BetterClipboard קוראת שינויים כשהם מגיעים. אם העתקה חדשה מחליפה את הקודמת לפני שהיישום מספיק לקרוא אותה, הוא שומר את ההעתקה האחרונה שמותר לשמור וסופר את השינויים שנדרסו ([איך זה עובד](https://nucs.github.io/BetterClipboard/docs/how-it-works.html), באנגלית).
- **פרטית.** בלי טלמטריה ובלי חשבון; הבקשה היחידה שהיא שולחת מעצמה היא בדיקת עדכונים יומית, שמתג מכבה. ההיסטוריה מוצפנת במנוחה, העתקות שאפליקציות מסמנות כפרטיות ו-46 מנהלי סיסמאות נשארים בחוץ, ו-*שכח לצמיתות* משאיר סוד בחוץ לתמיד ([פרטיות](#privacy)).
- **שורת פקודה, &lrm;`bclip`&lrm;,** לסקריפטים ולסוכני AI: הצגה, חיפוש, grep וקריאה של ההיסטוריה שלכם, או המתנה להעתקה הבאה שלכם, עם פלט JSON ([שורת פקודה](#command-line-for-scripts-and-ai-agents)).
- **התקנה בשורה אחת**, לכל משתמש ובלי הרשאות מנהל, או לכל המשתמשים של מחשב ([התקנה](#install)).
- **עדכונים רק באישורכם.** לחצן העדכון נדלק כשיוצאת גרסה חדשה, ושום דבר לא מותקן עד שאתם אומרים ([עדכונים](#updates)).
- **בשפה שלכם:** English,&rlm; 简体中文,&rlm; Русский,&rlm; Español ועברית, בכל הורדה. ההפעלה הראשונה שואלת באיזו מהן.
- **הגדרות שאפשר לחפש בהן**, גם עם שגיאות הקלדה, לכל דבר, החל בערכת הנושא וכלה במקום שבו החלונית נפתחת ([שימוש](#use)).

<table>
<tr>
<td width="33%" align="center"><img src="../images/gallery/regex-search.png" alt="החלונית מחפשת עם ביטוי רגולרי: המתג .* מופעל, ומתחתיו הפריטים שמתאימים."><br><sub><b>חיפוש,</b> כולל ביטויים רגולריים</sub></td>
<td width="34%" align="center"><img src="../images/gallery/group-view.png" alt="החלונית מציגה קבוצה אחת, NumSharp, כשעמודת הקבוצות פתוחה משמאל."><br><sub><b>קבוצות</b> למה שאתם משתמשים בו שוב</sub></td>
<td width="33%" align="center"><img src="../images/gallery/claude-tab.png" alt="הכרטיסייה Claude: הנחיות שנשלחו ל-Claude Code, החדשות ראשונות, עם הפרויקט שלהן ומתי נשלחו."><br><sub><b>ההנחיות שלכם</b> ל-Claude Code ול-Codex</sub></td>
</tr>
</table>
<table>
<tr>
<td width="50%" align="center"><img src="../images/gallery/text-viewer.png" alt="תצוגת הטקסט מציגה הערה ב-Markdown: כותרות, רשימות וקוד מצוירים בצבע."><br><sub><b>תצוגת הטקסט:</b> Markdown מצויר, קוד בצבע</sub></td>
<td width="50%" align="center"><img src="../images/gallery/image-viewer.png" alt="תצוגת התמונות מציגה צילום מסך מוגדל, ומעליו השם, הפורמט, הגודל והתיקייה של הקובץ שלו."><br><sub><b>תצוגת התמונות,</b> עם הקובץ של התמונה</sub></td>
</tr>
</table>

<a id="install"></a>
## התקנה

<a id="for-every-user-of-a-pc"></a>&rlm;Windows 10 (גרסה 2004 ואילך) או 11, &rlm;x64 או ARM64.

- &rlm;**PowerShell**, בלי הרשאות מנהל. תוכנית ההתקנה משתלטת על Win+V, ולכן סייר הקבצים מופעל מחדש פעם אחת:
  ```powershell
  irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
  ```
- &rlm;**Microsoft Store**, חתומה על ידי Microsoft ומתעדכנת דרך החנות:
  <a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/he%20dark.svg" width="160" alt="הורדה מ-Microsoft Store" align="absmiddle"></a>
  או &lrm;`winget install 9PHL574X9BF9 --source msstore`&lrm;
- **גרסה ניידת**: חלצו את קובץ ה-zip מ[הגרסה האחרונה](https://github.com/Nucs/BetterClipboard/releases/latest) לכל מקום שתרצו והריצו את &lrm;`BetterClipboard.exe`&lrm;.

<details>
<summary><b>התקנה מתקדמת</b></summary>

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -NoTakeOverWinV
```

| אפשרות | השפעה |
|---|---|
| &lrm;`-NoTakeOverWinV`&lrm; | השארת Win+V ל-Windows;&rlm; BetterClipboard נפתח עם הקיצורים של &lrm;`-Hotkey`&lrm;, ואם אין כאלה, עם &lrm;<kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd>&lrm; |
| &lrm;`-Hotkey A, B, …`&lrm; | קיצורים משלכם, במקום אלה שהוגדרו קודם (Win+V נשאר ראשון, אלא אם משתמשים ב-&lrm;`-NoTakeOverWinV`&lrm;) |
| &lrm;`-TakeOverWinV`&lrm; | השתלטות מחדש על Win+V בעדכון שהקיצורים שלו כבר לא כוללים אותו (ברירת המחדל בהתקנה חדשה) |
| &lrm;`-AllUsers`&lrm; | התקנה לכל משתמשי המחשב, ב-PowerShell כמנהל מערכת (עם &lrm;`-Uninstall`&lrm;: הסרת העותק הזה) |
| &lrm;`-UIAccess`&lrm; / &lrm;`-NoUIAccess`&lrm; | התקנה ב-Program Files, והחלונית נפתחת מעל תפריט התחל והחיפוש (כמנהל מערכת) / ביטול של זה |
| &lrm;`-AddToPath`&lrm; | הוספת &lrm;`bclip`&lrm; ל-PATH שלכם (הוא עונה כש-*שורת פקודה (bclip)* מופעלת בהגדרות) |
| &lrm;`-NoUpdateCheck`&lrm; | בלי בדיקת עדכונים יומית (אפשר להפעיל אותה מאוחר יותר ב-*הגדרות › עדכונים*) |
| &lrm;`-NoErrorReports`&lrm; | בלי דוחות שגיאה, ובלי השאלה עליהם (אפשר לשנות זאת מאוחר יותר ב-*הגדרות › פרטיות*) |
| &lrm;`-NoStartup`&lrm; / &lrm;`-NoShortcut`&lrm; / &lrm;`-NoLaunch`&lrm; | בלי הפעלה עם Windows / בלי קיצור דרך בתפריט התחל / בלי הפעלה עכשיו |
| &lrm;`-Version X.Y.Z`&lrm; | גרסה אחרת מהאחרונה |
| &lrm;`-Package <zip>`&lrm; / &lrm;`-PackageSha256 <hash>`&lrm; | התקנה מקובץ zip של גרסה בדיסק (בלי חיבור לרשת) / ה-SHA-256 שחייב להיות לקובץ הזה |
| &lrm;`-InstallDir <path>`&lrm; | תיקייה אחרת (עותק שהותקן במקום אחר עובר אליה) |
| &lrm;`-Repository <owner/name>`&lrm; | התקנה מ-fork |
| &lrm;`-Uninstall`&lrm; | הסרה; Win+V והקיצורים האחרים שנלקחו מסייר הקבצים חוזרים ל-Windows |
| &lrm;`-RemoveData`&lrm; / &lrm;`-KeepWinVReleased`&lrm; | עם &lrm;`-Uninstall`&lrm;: מחיקת ההיסטוריה גם כן / בלי להחזיר את Win+V לסייר הקבצים |

&rlm;&lrm;`-Update`&lrm;,&rlm; &lrm;`-ResultPath`&lrm;,&rlm; &lrm;`-LogPath`&lrm; ו-&lrm;`-KeepProcessId`&lrm; משמשים את לחצן העדכון של האפליקציה עצמה ואת מהדורת Microsoft Store. הגרסאות לא חתומות בחתימת קוד: אם SmartScreen עוצר הורדה, בחרו *מידע נוסף › הפעל בכל זאת*.

</details>

&rlm;Intune, כלי RMM,&rlm; Chocolatey וכל שאר הדרכים:
[באתר התיעוד](https://nucs.github.io/BetterClipboard/docs/ways-to-install.html) (באנגלית).

<a id="microsoft-store-edition"></a>
### מהדורת Microsoft Store

<a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/he%20dark.svg" width="160" alt="הורדה מ-Microsoft Store"></a>

חתומה על ידי Microsoft ומתעדכנת דרך החנות. היא שואלת לפני שהיא רושמת משהו, עונה ל-Win+V כל עוד היא פועלת בלי לשנות שום הגדרה של Windows, ומשתפת את ההיסטוריה שלכם עם כל שאר סוגי ההתקנה.

<a id="updates"></a>
## עדכונים

**גרסאות חדשות מגיעות כשאתם אומרים.** לחצן העדכון בחלונית נדלק כשיוצאת גרסה חדשה. *עדכן והפעל מחדש* מוריד אותה מ-GitHub, בודק אותה מול סכומי הביקורת של הגרסה ומתקין אותה, בלי לגעת בהיסטוריה שלכם. שום דבר לא מותקן בלי הלחיצה שלכם.

הבדיקה רצה פעם ביום, שולחת רק את גרסת האפליקציה, ונכבית ב-*הגדרות › עדכונים*. את מהדורת Microsoft Store מעדכנת החנות.

<p align="center">
  <img src="../images/update.png" width="640" alt="תיבת הדו-שיח של העדכון, פתוחה מתחת ללחצן העדכון המודגש בכותרת החלונית. כתוב בה ש-BetterClipboard 0.2.5 זמין ואיזו גרסה יש לכם, עם הלחצנים עדכן והפעל מחדש ואחר כך, והקישור דלג על הגרסה הזו. מתחתם: מה חדש, קישור לצפייה ב-GitHub והערות הגרסה עם פקודה, טקסט, קישור ורשימה.">
</p>

<a id="use"></a>
## שימוש

לחצו &lrm;<kbd>Win</kbd>+<kbd>V</kbd>&lrm;: החלונית נפתחת ליד סמן הטקסט שלכם, על ההעתקה האחרונה שלכם. הקלידו כדי לחפש, &lrm;<kbd>Enter</kbd>&lrm; מדביק באפליקציה שממנה הגעתם, ו-&lrm;<kbd>Esc</kbd>&lrm; סוגר. לחצן ההצמדה בכותרת החלונית משאיר אותה פתוחה, כדי להדביק פריט אחרי פריט.

| מקש | פעולה |
|---|---|
| &lrm;<kbd>↑</kbd>&lrm; &lrm;<kbd>↓</kbd>&lrm; · &lrm;<kbd>←</kbd>&lrm; &lrm;<kbd>→</kbd>&lrm; | פריטים · כרטיסיות |
| &lrm;<kbd>Enter</kbd>&lrm; · &lrm;<kbd>Shift</kbd>+<kbd>Enter</kbd>&lrm; | הדבקה · הדבקה כטקסט רגיל |
| &lrm;<kbd>Ctrl</kbd>+<kbd>P</kbd>&lrm; · &lrm;<kbd>Del</kbd>&lrm; | הצמדה · מחיקה |
| &lrm;<kbd>F2</kbd>&lrm; · &lrm;<kbd>F3</kbd>&lrm; | עריכה · הצגה מלאה |
| &lrm;<kbd>Ctrl</kbd>+<kbd>G</kbd>&lrm; | קבוצות |

<details>
<summary><b>כל המקשים</b></summary>

| מקש | פעולה |
|---|---|
| *הקלדה* | חיפוש; &lrm;<kbd>Alt</kbd>+<kbd>C</kbd>&lrm; / &lrm;<kbd>W</kbd>&lrm; / &lrm;<kbd>E</kbd>&lrm; / &lrm;<kbd>F</kbd>&lrm; מפעילים ומכבים התאמת רישיות, מילה שלמה, ביטוי רגולרי ו-FUZZ |
| &lrm;<kbd>↑</kbd>&lrm; על הפריט העליון | מעבר לעמודת הקבוצות |
| &lrm;<kbd>Ctrl</kbd>+<kbd>1</kbd>&lrm;…&lrm;<kbd>9</kbd>&lrm; | הדבקת הפריט ה-n |
| &lrm;<kbd>Ctrl</kbd>+<kbd>Enter</kbd>&lrm; | הרצה חוזרת של פקודת Win+R (&lrm;<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd>&lrm;: כמנהל מערכת) |
| &lrm;<kbd>Ctrl</kbd>+<kbd>T</kbd>&lrm; | מתן כותרת לפריט |
| &lrm;<kbd>Menu</kbd>&lrm; או לחיצה ימנית | תפריט הפריט; על כרטיסייה, תפריט הכרטיסייה (הזזה, הסתרה) |
| גרירת מקום ריק / קצה | הזזת החלונית / שינוי גודלה |
| השארת העכבר על תמונה או על טקסט ארוך | הצצה בכולם |

</details>

<details>
<summary><b>הגדרות</b></summary>

מהסמל באזור ההודעות; &lrm;<kbd>Ctrl</kbd>+<kbd>F</kbd>&lrm; מחפש בהן, גם עם שגיאות הקלדה.

- **קיצור מקשים:** המקשים שפותחים את החלונית ([בחירת קיצורי מקשים](https://nucs.github.io/BetterClipboard/docs/choosing-shortcuts.html), באנגלית).
- **חלונית:** איפה היא נפתחת, להשאיר את המקלדת באפליקציה, מוצמדים ראשונים, *פתיחה תמיד בכרטיסייה "הכול"*, כותרות כרטיסים, שורות בכל כרטיס, הצצה בריחוף, לחצני הכותרת, ערכת נושא ושקיפות.
- **הדבקה** ו**קליטה:** הדבקה אחרי בחירה, השהיה, ומה לרשום.
- **היסטוריה:** כמה פריטים, בני כמה זמן, באיזה גודל, ותקציב הגודל.
- **פרטיות:** אפליקציות מוחרגות, *נשכחו לצמיתות*, שורת הפקודה, ניקוי ההיסטוריה.
- **הלוח של Windows**, **שילובים**, **אפליקציה**, **עדכונים** ו**צד שלישי**.

</details>

<a id="tabs"></a>
### כרטיסיות

| כרטיסייה | מה היא מציגה | מתי היא מוצגת |
|---|---|---|
| הכול, מוצמדים, טקסט, תמונות, קישורים | ההיסטוריה שלכם, והפריטים המוצמדים, הטקסטים, התמונות והקישורים שבה | תמיד |
| קבצים | קבצים שהועתקו בסייר הקבצים, וטקסט שאינו אלא נתיבים | תמיד |
| [ShareX](#sharex-screenshots), [צילומי מסך](#snipping-tool-and-winprtscn) | צילומי המסך שהם שמרו | ברגע שיש אחד |
| [Notepad++](#notepad)&lrm; | הכרטיסיות שלו שלא נשמרו, והקבצים שאתם פותחים בו | ברגע שיש משהו ממנו |
| [הפעלה](#winr-history) | פקודות ה-Win+R שלכם | ברגע שאתם מריצים אחת |
| [Pwsh](#powershell-and-command-prompt) | ההיסטוריה של PowerShell עצמו | כשיש לו כזו |
| [Cmd](#powershell-and-command-prompt) | מה שאתם מקלידים בחלונות שורת הפקודה | תמיד |
| [Claude,&rlm; Codex](#claude-code-and-codex-prompts) | ההנחיות שאתם שולחים להם | כשיש להם הנחיות |
| [Everything](#everything) | קבצים שאתם פותחים ב-Everything | כשהוא מותקן |

לחיצה ימנית על כרטיסייה מזיזה אותה, מסתירה אותה, או מסתירה אותה יחד עם הפריטים שלה; *הצג את כל המוסתרות* מחזיר אותן. החלונית נפתחת בכרטיסייה שהשתמשתם בה לאחרונה, או תמיד ב"הכול" (*הגדרות › חלונית › פתיחה תמיד בכרטיסייה "הכול"*).

<a id="tabs-for-other-apps"></a>
## כרטיסיות לאפליקציות אחרות

1. השתמשו באפליקציות שלכם כרגיל: ShareX, כלי החיתוך, Notepad++&lrm;,&rlm; Win+R,&rlm; PowerShell, שורת הפקודה, Claude Code,&rlm; Codex,&rlm; Everything.
2. כל אחת שאתם משתמשים בה מקבלת כרטיסייה בחלונית, עם מה שהיא שמרה, הריצה או שלחה.
3. לא רוצים אחת מהן? כבו את המתג שלה ב-*הגדרות › שילובים*; *מחק את מה שנשמר…* מוחק את מה ש-BetterClipboard שמר ממנה (בקבצים של האפליקציה עצמה אף פעם לא נוגעים).

<p align="center">
  <img src="../images/prompts.png" width="417" alt="הכרטיסייה Claude בחלונית: הנחיות שנשלחו ל-Claude Code בפרויקט Acme, החדשה ביותר ראשונה, ולצד כל אחת מתי נשלחה; אחת נשלחה פעמיים. מעליהן, הכרטיסיות גלולות עד קבצים, צילומי מסך, הפעלה, Pwsh,&rlm; Cmd,&rlm; Claude ו-Codex.">
</p>

<a id="sharex-screenshots"></a>
### צילומי מסך של ShareX

כש-[ShareX](https://getsharex.com) מותקן, כל צילום מסך שהוא שומר נמצא בהיסטוריה שלכם ברגע שהקובץ נכתב. החלונית מקבלת כרטיסייה **ShareX** עם צילומי המסך האלה וכל מה שהעתקתם מ-ShareX. הדביקו אחד עם &lrm;<kbd>Enter</kbd>&lrm; כמו כל פריט אחר.

- **היכן הוא מחפש.** BetterClipboard קורא את ההגדרות של ShareX עצמו:
  - התיקייה האישית: מצב נייד, הערך &lrm;`PersonalPath`&lrm; ברישום, או &lrm;`PersonalPath.cfg`&lrm;;
  - תיקיית צילומי המסך: הנתיב המותאם אישית והחלופה שלו;
  - תבניות תיקיות המשנה: &lrm;`%y-%mo`&lrm; כברירת מחדל, ועוד תיקיות נפרדות לכל מקש קיצור.

  הוא מייבא רק מתיקיות שהתבניות האלה יכולות ליצור, כך שתמונות אחרות שנשמרות בקרבת מקום (תיקייה מסונכרנת של הטלפון, למשל) נשארות בחוץ. &lrm;`UploadersConfig.json`&lrm;, שבו ShareX שומר את פרטי הכניסה להעלאה, לעולם לא נפתח.
- **שום דבר כתוב למחצה, שום דבר לא חסר.** קובץ נקרא רק אחרי ש-ShareX סיים לכתוב אותו. צילומי מסך שנשמרו כש-BetterClipboard לא פעל מגיעים בהפעלה הבאה שלו, עד 100 החדשים ביותר. בפעם הראשונה נחשבים רק צילומי מסך חדשים; הארכיון הקיים שלכם לא נפגע.
- **מדולגים:**
  - תמונות ממוזערות;
  - הקלטות מסך ב-GIF וסרטונים;
  - הכול, כל עוד *השהיית הקליטה* מופעלת.

  הוסיפו את &lrm;`ShareX`&lrm; ל-*אפליקציות מוחרגות* כדי להשאיר את ShareX בחוץ לגמרי, או כבו את *הגדרות › שילובים › צילומי מסך של ShareX*.
- צילומי מסך ש-ShareX רק מעלה או רק מעתיק אינם קבצים. ההעתקות עדיין מגיעות דרך הקליטה הרגילה של הלוח ומופיעות באותה כרטיסייה. תמונה שגם הועתקה וגם נשמרה נשמרת פעם אחת.

<a id="snipping-tool-and-winprtscn"></a>
### כלי החיתוך ו-Win+PrtScn

&rlm;Windows שומר את צילומי המסך שלכם ב-*תמונות › צילומי מסך*: השמירה האוטומטית של כלי החיתוך (&lrm;<kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd>&lrm;, &lrm;<kbd>PrtScn</kbd>&lrm;) ו-&lrm;<kbd>Win</kbd>+<kbd>PrtScn</kbd>&lrm;. כל אחד מהם נמצא בהיסטוריה שלכם ברגע ש-Windows מסיים לכתוב אותו, בכרטיסייה **צילומי מסך**. הכרטיסייה מופיעה ברגע שיש בהיסטוריה שלכם צילום מסך מהם, ונעלמת כשמוחקים את האחרון.

- **פריט אחד לכל תמונה.** כלי החיתוך גם מעתיק כל גזיר ללוח. ההעתקה והקובץ השמור הופכים לפריט אחד.
- **שום דבר לא חסר.** צילומי מסך שנשמרו כש-BetterClipboard לא פעל מגיעים בהפעלה הבאה שלו, עד 100 החדשים ביותר. בפעם הראשונה, צילומי המסך שכבר נמצאים בתיקייה לא נפגעים.
- **אף פעם לא מפריע.** BetterClipboard קורא קובץ בלי לנעול אותו, כך ש-Windows תמיד יכול לסיים לכתוב אותו.
- **רק צילומי מסך טריים.** תמונה שתעתיקו או תעבירו לתיקייה מאוחר יותר לא מיובאת.
- **ההגדרות של כלי החיתוך עצמו** מוצגות ב-*הגדרות › שילובים*: האם הוא שומר אוטומטית, והאם הוא שומר לתיקייה משלו (BetterClipboard לא עוקב אחרי התיקייה ההיא).

<a id="notepad"></a>
### &rlm;Notepad++&lrm;

&rlm;[Notepad++](https://notepad-plus-plus.org/)&lrm; שומר את הטקסט של כרטיסיות "new" שלא נשמרו בקובצי גיבוי, ושוכח אותו כשסוגרים כרטיסייה כזו. BetterClipboard שומר אותו בכרטיסייה **Notepad++&lrm;**, יחד עם הנתיב המלא של כל קובץ שאתם פותחים ב-Notepad++&lrm; וכל מה שאתם מעתיקים בו. הכרטיסייה מופיעה ברגע שיש בהיסטוריה שלכם משהו מ-Notepad++&lrm;. שני מתגים ב-*הגדרות › שילובים*: *כרטיסיות Notepad++&lrm; שלא נשמרו* ו-*קבצים שנפתחו ב-Notepad++&lrm;*.

- **כרטיסיות שלא נשמרו, תמיד מעודכנות.** כרטיסייה נקראת מהגיבוי של Notepad++&lrm; ברגע שמפסיקים להקליד בה לדקה (לכל המאוחר חמש דקות אחרי השינוי הראשון שלה, אם ממשיכים להקליד). שינוי קטן מעדכן את הפריט של הכרטיסייה במקומו, והכרטיס אומר מתי נערך. ברגע שיותר מחמישית מהטקסט נעלמה (נמחקה או נכתבה מחדש, במצטבר על פני העריכות), הגרסה הישנה נשארת כפריט נפרד והטקסט החדש הופך לפריט חדש. הוספת טקסט לעולם לא מפצלת כרטיסייה. הכרטיס נותן את שם הכרטיסייה ("new 3"), גם אחרי שמשנים את שמה.
- **קבצים שאתם פותחים, כאילו העתקתם את הנתיב שלהם.** פתיחת קובץ ב-Notepad++&lrm; שמה את הנתיב המלא שלו בהיסטוריה שלכם; פתיחה נוספת שלו מאוחר יותר מעבירה את הפריט הזה מהתאריך הישן שלו לראש הרשימה. BetterClipboard שואל Notepad++&lrm; פועל אילו קבצים פתוחים בו. קבצים ש-Notepad++&lrm; משחזר מההפעלה הקודמת שלו כשהוא מופעל לא נחשבים; קבצים שאיתם אתם מפעילים אותו (לחיצה כפולה בסייר הקבצים) נחשבים.
- **בפעם הראשונה** מיובאות הכרטיסיות שלא נשמרו ש-Notepad++&lrm; זוכר באותו רגע. קבצים שנפתחו לפני כן — לא.
- **לעולם לא מפריע ל-Notepad++&lrm;.** הקבצים שלו נקראים בלי לנעול אותם, ושום דבר ב-Notepad++&lrm; לא משתנה לעולם. BetterClipboard פונה רק ל-Notepad++&lrm; שחתום על ידי היוצרים שלו. *השהיית הקליטה*, *אפליקציות מוחרגות* (הוסיפו &lrm;`notepad++`&lrm;) ומגבלת הגודל חלים.
- **מחיקת הפריט של כרטיסייה** מכובדת: הטקסט הזה לא חוזר, והשינוי הבא של הכרטיסייה הוא פריט חדש.
- **לא נראה:** קובץ שנפתח שוב כשהוא עדיין פתוח ב-Notepad++&lrm; &rlm;(Notepad++&lrm; רק עובר לכרטיסייה שלו); כרטיסיות שלא נשמרו כשבהגדרות של Notepad++&lrm; כבויים צילום מצב ההפעלה והגיבוי התקופתי (*Settings › Preferences › Backup › Enable session snapshot and periodic backup*; *הגדרות › שילובים* אומר זאת); &rlm;Notepad++&lrm; שרץ כמנהל מערכת כש-BetterClipboard לא.

<a id="winr-history"></a>
### היסטוריית Win+R

&rlm;Windows זוכר רק את 26 פקודות Win+R האחרונות שלכם. BetterClipboard שומר כל פקודה שאתם מריצים עם &lrm;<kbd>Win</kbd>+<kbd>R</kbd>&lrm;, בכרטיסייה **הפעלה**, החל מ-26 הפקודות ש-Windows זוכר היום. הכרטיסייה מופיעה ברגע שיש בה פקודה: אם Windows לא זוכר אף אחת, עם הפקודה הראשונה שתריצו.

- &rlm;&lrm;<kbd>Enter</kbd>&lrm; מדביק פקודה. &lrm;<kbd>Ctrl</kbd>+<kbd>Enter</kbd>&lrm; מריץ אותה שוב, כמו שתיבת הדו-שיח הפעלה עושה; &lrm;<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd>&lrm; מריץ אותה כמנהל מערכת. שתי הפעולות נמצאות גם בתפריט הפריט.
- הרשימה של Windows עצמו לעולם לא משתנה.
- &rlm;Windows רושם פקודה רק כשהיא רצה בהצלחה. כשמריצים שוב את הפקודה החדשה ביותר, הרשימה של Windows לא משתנה, ולכן ההרצה הזו לא נראית (הפקודה כבר נמצאת בכרטיסייה).

<a id="powershell-and-command-prompt"></a>
### שורת הפקודה ו-PowerShell

- **&rlm;Pwsh** מציגה את קובץ ההיסטוריה של [PowerShell](https://learn.microsoft.com/powershell/) עצמו: כל פקודה שהקלדתם ב-PowerShell 7 או ב-Windows PowerShell, החדשה ביותר ראשונה. החיפוש מגיע לכולן, גם לישנות שהחץ למעלה של PowerShell כבר לא טוען.
- **&rlm;Cmd** מציגה את הפקודות שהוקלדו בחלונות שורת הפקודה שלכם. שורת הפקודה שוכחת אותן כשהחלון שלה נסגר, ולכן BetterClipboard קורא את החלונות הפתוחים שלכם כל 30 שניות ושומר את מה שראה. חלונות שתוכנות אחרות פותחות (כלי בנייה, סוכני AI) מדולגים. חלון שנסגר תוך 30 שניות מהקריאה האחרונה שלו מאבד את הפקודות שהוקלדו מאז.

אף אחת מהכרטיסיות לא ממלאת את ההיסטוריה שלכם: פקודה הופכת לפריט היסטוריה רק כשמדביקים, מעתיקים, מצמידים או מקבצים אותה. היא עדיין מופיעה פעם אחת, במקומה בין הפקודות: למעלה רק כל עוד השתמשתם בה אחרי הפקודה החדשה ביותר. &lrm;<kbd>Del</kbd>&lrm; מסתיר פקודה עד שתקלידו אותה שוב, ו-*שכח לצמיתות* משאיר אותה בחוץ לתמיד. הקובץ של PowerShell וחלונות שורת הפקודה לעולם לא משתנים.

<a id="everything"></a>
### &rlm;Everything

כש-[Everything](https://www.voidtools.com/) של voidtools מותקן, הכרטיסייה **Everything** מציגה את הקבצים והתיקיות שפתחתם מתוצאות Everything, החדשים ביותר ראשונים וכמה פעמים, ובנוסף כל מה שהעתקתם ב-Everything.

- &rlm;&lrm;<kbd>Enter</kbd>&lrm; מדביק את הקובץ עצמו, כמו ש-*העתק* בסייר הקבצים היה עושה. &lrm;<kbd>Shift</kbd>+<kbd>Enter</kbd>&lrm; מדביק את הנתיב שלו כטקסט.
- בתפריט הפריט יש *פתח*, *הצג בסייר הקבצים* ו-*הצג ב-Everything*. פריטי קבצים בכל מקום בהיסטוריה שלכם מקבלים גם הם את *הצג ב-Everything*.
- &rlm;&lrm;<kbd>Del</kbd>&lrm; מסתיר קובץ עד שתפתחו אותו שוב ב-Everything. שום דבר ב-Everything לא משתנה לעולם.
- &rlm;BetterClipboard מדבר רק עם Everything ש-voidtools חתמה עליו, ושואל אותו על הקבצים שפתחתם רק כשהכרטיסייה נטענת. כל עוד Everything לא פועל, הכרטיסייה מציגה את ההיסטוריה ש-Everything שמר בדיסק.
- ל-Everything Lite אין ממשק לכך, ולכן הוא לא נתמך.

<a id="claude-code-and-codex-prompts"></a>
### הנחיות של Claude Code ו-Codex

כל הנחיה שאתם שולחים ל-[Claude Code](https://claude.com/product/claude-code) או ל-[Codex](https://openai.com/codex/) נשמרת במסד הנתונים המוצפן של BetterClipboard, גם אחרי שהניקוי של Claude Code עצמו מסיר הנחיות ישנות מההיסטוריה שלו.

- **מאיפה:** הקובץ &lrm;`history.jsonl`&lrm; של Claude Code בתיקיית התצורה שלו (&lrm;`%USERPROFILE%\.claude`&lrm;, או &lrm;`CLAUDE_CONFIG_DIR`&lrm;), וקובצי הסשן וההיסטוריה של Codex ב-&lrm;`%USERPROFILE%\.codex`&lrm; (או &lrm;`CODEX_HOME`&lrm;).
- **מתי:** ההנחיות ששלחתם קודם מיובאות בהפעלה הראשונה. אחר כך כל הנחיה חדשה מגיעה ברגע שהסוכן כותב אותה; BetterClipboard קורא רק את הבתים החדשים.
- **הכרטיסיות Claude ו-Codex** מציגות כרטיס אחד לכל הנחיה, החדשה ביותר ראשונה, עם תיקיית הפרויקט שלה, מתי שלחתם אותה לאחרונה וכמה פעמים. &lrm;<kbd>Enter</kbd>&lrm; מדביק אותה, &lrm;<kbd>Ctrl</kbd>+<kbd>P</kbd>&lrm; שומר אותה בהיסטוריית הלוח שלכם, ו-&lrm;<kbd>Del</kbd>&lrm; מוחק אותה עד שתשלחו אותה שוב. הנחיה שהדבקתם או הצמדתם מופיעה פעם אחת, לפי המאוחר מבין מתי השתמשתם בה ומתי שלחתם אותה לאחרונה.
- **בנפרד:** הנחיות לעולם לא מופיעות תחת *הכול*, ולעולם לא נספרות במגבלות של ההיסטוריה שלכם.
- **רק שלכם:** סוכני המשנה של Codex והרצות &lrm;`codex exec`&lrm; נשארים בחוץ. תמונות נספרות, לא נשמרות.
- הפקודה &lrm;`bclip prompts`&lrm; מציגה אותן ומחפשת בהן ממסוף. *מחק את מה שנשמר…* בכרטיס שבהגדרות מוחק את מה שנשמר ([מחיקת מה שמקור השאיר](#tabs-for-other-apps)).

<a id="command-line-for-scripts-and-ai-agents"></a>
## שורת פקודה לסקריפטים ולסוכני AI

הכלי &lrm;`bclip`&lrm; מאפשר למסופים, לסקריפטים ולסוכני תכנות מבוססי AI &rlm;(Claude Code,&rlm; Codex,&rlm; Copilot CLI, …) לעבוד עם ההיסטוריה שלכם: להציג אותה, לחפש בה ולהריץ עליה grep, לקרוא כל פריט בדיוק כפי שהועתק, להחזיר משהו ללוח, או לחכות להעתקה הבאה שלכם. הוא מגיע לצד האפליקציה ושואל את ה-BetterClipboard שפועל — הוא לעולם לא פותח בעצמו את ההיסטוריה המוצפנת — ומפעיל את BetterClipboard ברקע אם צריך.

</div>

> [!IMPORTANT]
> **כברירת מחדל הוא כבוי.** הפעילו אותו ב-*הגדרות › שורת פקודה (bclip)* ולחצו *הוסף את bclip ל-PATH* (או התקינו עם &lrm;`-AddToPath`&lrm;). כל עוד הוא מופעל, כל תוכנית שרצה בשמכם יכולה לקרוא דרכו את היסטוריית הלוח שלכם — אותו אמון שאתם כבר נותנים לתוכניות האלה עם הקבצים שלכם. חשבונות Windows אחרים והרשת לא יכולים להתחבר, וכל פקודה נרשמת ביומן רק לפי השם שלה, לעולם לא עם תוכן.

<div dir="rtl">

| פקודה | מה היא עושה |
|---|---|
| &lrm;`bclip list [-n 20] [-f FILTER] [-s 2h]`&lrm; | פריטים אחרונים: מזהה (&lrm;`*`&lrm; = מוצמד), סוג, גיל, האפליקציה המקורית, שורה ראשונה. &rlm;&lrm;`FILTER`&lrm; הוא &lrm;`pinned`&lrm;, &lrm;`text`&lrm;, &lrm;`images`&lrm;, &lrm;`links`&lrm; או &lrm;`files`&lrm; (כולל נתיבים שהועתקו, מסוג &lrm;`path`&lrm;), או כרטיסייה: &lrm;`sharex`&lrm;, &lrm;`snipping`&lrm;, &lrm;`notepad++`&lrm;, &lrm;`run`&lrm;, &lrm;`pwsh`&lrm;, &lrm;`cmd`&lrm;, &lrm;`claude`&lrm;, &lrm;`codex`&lrm;, &lrm;`everything`&lrm; |
| &lrm;`bclip search <words…>`&lrm; | פריטים שמכילים את כל המילים (לפי מחרוזת חלקית, בכל שפה) |
| &lrm;`bclip grep [-i] <regex>`&lrm; | שורות מתאימות בצורה &lrm;`id:line: text`&lrm;, כמו &lrm;`grep -n`&lrm; |
| &lrm;`bclip get [ID \| -r N] [--format text\|html\|rtf\|files\|png] [-o FILE]`&lrm; | התוכן של פריט, בית אחר בית (כברירת מחדל: האחרון); תמונות צריכות &lrm;`-o file.png`&lrm; |
| &lrm;`bclip copy [ID] [--plain]`&lrm; | החזרת פריט ללוח, כמו בחירתו בחלונית |
| &lrm;`bclip put <text>`&lrm; או &lrm;`… \| bclip put`&lrm; | העתקת טקסט (או הקלט הסטנדרטי) ללוח ולהיסטוריה |
| &lrm;`bclip pin [ID]`&lrm; · &lrm;`unpin [ID]`&lrm; · &lrm;`delete ID`&lrm; | שמירת פריט לתמיד, שחרורו, או מחיקתו |
| &lrm;`bclip forget ID`&lrm; | שכח לצמיתות: מחיקת הפריט ואף פעם לא לרשום שוב את התוכן שלו (ביטול רק בהגדרות) |
| &lrm;`bclip wait [-t 60]`&lrm; | המתנה עד שתעתיקו משהו, ואז הדפסתו |
| &lrm;`bclip prompts [words…] [-a claude\|codex] [--all]`&lrm; | ההנחיות שלכם ל-Claude Code ול-Codex מהארכיון, החדשה ביותר ראשונה, שורה אחת לכל טקסט (&lrm;`--all`&lrm;: שורה אחת לכל שליחה); מילים מחפשות בהן |
| &lrm;`bclip prompt ID [-o FILE]`&lrm; | הנחיה אחת מהארכיון, בדיוק כפי ששלחתם אותה |
| &lrm;`bclip status`&lrm; | גרסה, ספירות פריטים, הנחיות בארכיון, סטטיסטיקת קליטה |

עם המסננים &lrm;`pwsh`&lrm;, &lrm;`cmd`&lrm;, &lrm;`claude`&lrm;, &lrm;`codex`&lrm; ו-&lrm;`everything`&lrm;, הפקודה &lrm;`bclip list`&lrm; מציגה מה שהדבקתם, העתקתם או שמרתם מהכרטיסיות האלה. ההנחיות עצמן נמצאות ב-&lrm;`bclip prompts`&lrm;.

הוסיפו &lrm;`--json`&lrm; לכל פקודה לפלט מובנה (מזהים, סוגים, זמנים, האפליקציה המקורית, פורמטים, התאמות grep, והקובץ של תמונה: נתיב, שם, פורמט, גודל ותאריכים). קודי יציאה: &lrm;`0`&lrm; הצלחה · &lrm;`1`&lrm; לא נמצא כלום או שהזמן תם · &lrm;`2`&lrm; שימוש שגוי · &lrm;`3`&lrm; אין גישה ל-BetterClipboard או ששורת הפקודה כבויה · &lrm;`4`&lrm; שגיאה אחרת. &lrm;`bclip help <command>`&lrm; מציג את כל האפשרויות. &lrm;`bclip`&lrm; תמיד עונה באנגלית, לא משנה מה השפה של האפליקציה או של Windows: סקריפטים וסוכנים מסתמכים על הפלט שלו.

```powershell
bclip get                                 # מה העתקתי זה עתה
bclip grep -i "exception|error" -s 1h     # שגיאות שהועתקו בשעה האחרונה, בצורה id:line: text
bclip search invoice --json               # תוצאות מובנות לסוכן
bclip get 42 -o shot.png                  # תמונה, כקובץ PNG שסוכן יכול לפתוח
bclip wait -t 120                         # העתיקו את עקבות המחסנית ואני אקרא אותן
git diff | bclip put                      # החזרת טקסט אליכם דרך הלוח
bclip list -f run -n 5                    # חמש פקודות Win+R האחרונות
bclip prompts migration -a claude         # מה שאלתי את Claude Code על ההגירה
```

<a id="privacy"></a>
## פרטיות

**הלוח שלכם לא יוצא מהמחשב שלכם לעולם.** ל-BetterClipboard אין טלמטריה ואין חשבון, והוא לא שולח לאף אחד שום דבר עליכם, על המחשב שלכם או על הלוח שלכם, מלבד דוחות השגיאה שאתם מתירים.

- **בקשה אחת משלו:** פעם ביום הוא מבקש מ-GitHub את הרשימה הציבורית של הגרסאות של הפרויקט הזה (&lrm;`https://api.github.com/repos/Nucs/BetterClipboard/releases`&lrm;), ומציין רק את גרסת האפליקציה ([הצהרת הפרטיות של GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)). *הגדרות › עדכונים*, או התקנה עם &lrm;`-NoUpdateCheck`&lrm;, מכבים אותה. מהדורת Microsoft Store לא שולחת אף בקשה.
- **דוחות שגיאה, רק באישורכם:** כש-BetterClipboard קורס או מפסיק להגיב, הוא יכול לשלוח למפתח שלו דוח (אל &lrm;`https://reports.nucs.dev`&lrm;, שרץ על Cloudflare): סוג השגיאה, ההודעה שלה ואיפה בקוד היא קרתה, הגרסאות של האפליקציה ושל Windows, איך הוא הותקן, מספר אקראי של העותק הזה, השעה, ומה שכתבתם בתיבה *מה עשיתם?* שלו, אם כתבתם משהו. הוא שואל פעם אחת לפני שנשלח דוח כלשהו, ומראה מה דוח מכיל; עם *לשאול בכל פעם*, כל דוח מוצג לפני שהוא נשלח. הדוחות הופכים לבעיות (issues) ציבוריות ב-GitHub; תוכן הלוח שלכם לעולם לא מתווסף אליהם, אבל הודעת שגיאה יכולה לציין שם של קובץ או של תיקייה. *הגדרות › פרטיות* משנה את התשובה, והתקנה עם &lrm;`-NoErrorReports`&lrm; מכבה אותם. השרת שומר דוח 90 יום, ואת המדינה של כתובת הרשת שלכם, לעולם לא את הכתובת ([מדיניות הפרטיות של Cloudflare](https://www.cloudflare.com/privacypolicy/)).
- **כל השאר בלחיצה שלכם:** *בדוק עכשיו*, *עדכן והפעל מחדש*, תוכנית ההתקנה, קישור שאתם פותחים.
- **מוצפנת במנוחה:** ההיסטוריה נפתחת רק לחשבון שלכם, במחשב הזה.
- **נשאר בחוץ:** העתקות שמסומנות כפרטיות, 46 מנהלי סיסמאות, וכל מה שבחרתם עבורו *שכח לצמיתות*.
- **מה הוא קורא, כל מקור מופעל כברירת מחדל ועם מתג משלו בהגדרות:** ההיסטוריה של הלוח של Windows עצמה, תיקיות צילומי המסך שלכם, Notepad++&lrm;, רשימת Win+R, ההיסטוריה של PowerShell ושל שורת הפקודה, Everything, וההנחיות שאתם שולחים ל-Claude Code ול-Codex. הם רק נקראים, ואף פעם לא משתנים.
- **שורת הפקודה כבויה כברירת מחדל:** כל עוד *שורת פקודה (bclip)* מופעלת, תוכניות שרצות בשמכם יכולות לקרוא דרכה את ההיסטוריה.

מלבד בדיקת העדכונים, **התוכנית הזו לא תעביר שום מידע למערכות מקושרות אחרות, אלא אם המשתמש או האדם שמתקין או מפעיל אותה ביקש זאת במפורש.**

<a id="build-from-source"></a>
## בנייה מקוד המקור

נדרש [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) ב-Windows.

```powershell
dotnet build BetterClipboard.sln
dotnet test --solution BetterClipboard.sln        # בדיקות הלוח רצות בתחנת חלונות פרטית,
                                                  # ולכן לעולם לא נוגעות בלוח האמיתי שלכם
pwsh tools/release/package.ps1 -Version 0.1.0     # קובצי ה-zip וה-7z של הגרסה בדיוק + SHA256SUMS.txt
pwsh tools/release/package-msix.ps1 -Version 0.1.0 -Architectures x64 -NewTestCertificate
                                                  # חבילת Microsoft Store, חתומה למחשב בדיקה
```

</div>

> [!TIP]
> בזמן ניסויים, הגדירו את &lrm;`BETTERCLIPBOARD_DATA_DIR`&lrm; לתיקייה זמנית, כדי שההיסטוריה האמיתית שלכם תישאר נקייה.

<div dir="rtl">

כדי להריץ גרסה שבניתם בעצמכם כאפליקציה המותקנת שלכם, פרסמו אותה לתיקיית dev-builds של המחשב הזה (&lrm;`%LOCALAPPDATA%\BetterClipboard\dev-builds`&lrm;); לחצן העדכון של האפליקציה המותקנת יציע אותה אז:

```powershell
pwsh tools/release/publish-dev.ps1             # בונה את ה-commit של HEAD (לעולם לא שינויים שלא נשמרו) בתור X.Y.Z-dev.N.g<sha>
pwsh tools/release/publish-dev.ps1 -Install    # בפעם הראשונה: מתקין אותה מיד (גרסה מותקנת 0.2.9 או ישנה ממנה לא יודעת
                                               # לקרוא את התיקייה); לחצן העדכון עושה את השאר
```

לחצן העדכון של גרסת פיתוח תמיד מציע גם את הגרסה האחרונה מ-GitHub, כדרך חזרה.
הגרסאות נבנות על ידי [&lrm;`.github/workflows/release.yml`&lrm;](../../.github/workflows/release.yml) מתג &lrm;`v*`&lrm;.
התרגומים נמצאים בתוך הגרסה עצמה, קובץ אחד לכל שפה: [docs/localization.md](../localization.md) מסביר איך להוסיף שפה או לתקן מחרוזת.

<a id="license"></a>
## רישיון

&rlm;[MIT](../../LICENSE). רכיבי צד שלישי מפורטים ב-[THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md), ובאפליקציה ב-*הגדרות › צד שלישי*, יחד עם האפליקציות שהיא עובדת איתן (Claude Code,&rlm; Codex,&rlm; Everything,&rlm; PowerShell ו-ShareX), כל אחת עם הקישור הרשמי שלה. BetterClipboard אינו קשור ל-Anthropic,&rlm; Microsoft,&rlm; OpenAI,&rlm; voidtools או לצוות ShareX.

</div>
