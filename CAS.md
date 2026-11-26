# Rechnen mit Termen (CAS)

GeoAnim rechnet in Arbeitsblättern, Tests und Dokumenten mit **Termen und Funktionen** – exakt, mit Brüchen, Wurzeln
und π. So lassen sich Aufgaben mit zufälligen Zahlen je Gruppe stellen, deren Lösungen sicher stimmen. Die Terme stehen
in `::: let` (siehe [REFERENZ-MARKDOWN](REFERENZ-MARKDOWN.md#gruppen-und-zufall)), ausgegeben werden sie mit `{{…}}` –
als AsciiMath, also für `$…$`.

```markdown
::: let
a = random 2..4
b = random 1..3
f(x) = (x - a)(x + b)
g(x) = 1/2 x^2 - a x + 3
:::

Gegeben ist $f(x) = {{f(x)}}$. Multipliziere aus: [[${{expand(f(x))}}$]]
Nullstellen: $x_1 =$ [[{{a}}]], $x_2 =$ [[{{-b}}]]
Scheitelpunktform: $g(x) = {{vertex(g(x))}}$

{{table(g, -1..3)}}
```

Jede Gruppe bekommt ihre eigene Funktion; in der Lösung stehen die Ergebnisse zu ihren Zahlen.

## Funktionen und Terme

| In `::: let` | Bedeutung |
|---|---|
| `f(x) = a x^2 - 2x + 1` | eine **Funktion**: links ihr Name und ihre Variable (auch mehrere: `h(x, y) = …`); rechts sind Werte aus `let` eingesetzt (`a`), die Variable bleibt Variable, auch wenn es einen Wert gleichen Namens gibt |
| `t = 3x - 2(x + 1)` | ein **Term**: x ist eine Variable (ein Buchstabe, der kein Wert ist); `t` steht danach überall für den Term – `f(t)` setzt ihn für x ein |
| `z = f(2)` | ein **Wert** der Funktion, exakt (`9`, `2/3`, `4 - 5 sqrt(2)`) |
| `w = N(f(1/3), 2)` | als Dezimalzahl, auf 2 Stellen gerundet |
| `g(x) = derive(f(x))` | die **Ableitung** als neue Funktion (ohne eigene Zeile geht auch `f'(x)`) |
| `L = solve(f(x) = 0)` | die **Lösungen** einer Gleichung (siehe [Gleichungen lösen](#gleichungen-lösen)) |

Was mit dem CAS gerechnet wird und was wie bisher: Eine Zeile ist ein Term, wenn in ihr eine Funktion aus `let`, eine
Operation (unten), `sin`, `cos`, `tan`, `ln`, `log`, `exp`, `root`, `pi`, ein Term aus `let` oder eine **Variable**
(ein Buchstabe, der kein Wert ist) vorkommt. Alles andere rechnet wie bisher: Zahlen (`q = 7/2` ergibt 3,5;
`sqrt(8)` 2,8284271247), Texte, Listen, `random`, `alt`, `pick` … – bestehende Blätter bleiben, wie sie sind. Exakt
wird eine reine Zahl mit `exact(…)`: `{{exact(sqrt(72))}}` ergibt $6 sqrt(2)$.

Ein Tippfehler in einem Namen aus **einem** Buchstaben macht deshalb eine Variable statt eines Fehlers (`2^q` mit
fehlendem `q` ergibt den Term $2^q$); Namen aus mehreren Buchstaben, die es nicht gibt, sind weiter Fehler.

## Schreibweise der Terme

Wie in AsciiMath: `+ - * / ^`, Klammern, `:` für geteilt, `|x|` für den Betrag.

- **Malzeichen** darf fehlen: `2x`, `3(x + 1)`, `(x - 1)(x + 1)`, `a x^2`, `2pi`. Ein Wort aus mehreren Buchstaben ist
  ein Wert aus `let`, wenn es ihn gibt (`ae`), sonst ein Produkt seiner Buchstaben (`ab` = a·b).
- **Variablen**: ein Buchstabe (`x`, `t`), mit Ziffern (`x1`, `x_1`) oder ein griechischer (`alpha`).
- **Zahlen** mit Punkt: `0.5`. Sie bleiben exakt und werden als Dezimalzahl geschrieben (0,5 · 3 = 1,5); Brüche
  bleiben Brüche (1/2 · 3 = 3/2).
- **Konstanten**: `pi`, `e`.
- **Funktionen**: `sqrt(x)`, `root(3, x)` (dritte Wurzel), `abs(x)`, `exp(x)`, `ln(x)`, `log(x)` (Zehnerlogarithmus),
  `sin`, `cos`, `tan` (im Bogenmaß).
- `-x^2` ist −(x²); `2^-1` geht; `e^2x` ist e²·x wie in AsciiMath – also `e^(2x)`.

## Gleichungen lösen

`solve(links = rechts)` löst eine Gleichung, `solve(… = …, … = …)` ein Gleichungssystem. Ohne `=` heißt es `= 0`
(`solve(x^2 - 4)`). Die Variablen sind die Buchstaben, die in den Gleichungen vorkommen; kommen andere Buchstaben
vor (Parameter), nennt man die Variablen am Ende: `solve(a x + b = 0, x)`, `solve(… , …, x, y)`.

| Ausgabe | Ergebnis (Beispiele) |
|---|---|
| `{{L}}` | `x = 2`; `x_1 = -2; x_2 = 3` (mehrere, von klein nach groß); `L = {}` (keine); `L = RR` (jede Zahl: x = x); ein System: `x = 3, y = 2` |
| `{{set(L)}}` | als Menge: `L = {-2; 3}` |
| `{{count(L)}}` | wie viele (unendlich viele: −1) |
| `{{L[1]}}`, `{{L[2]}}` | eine Lösung; damit weiterrechnen: `{{f(L[2])}}`, `{{N(L[1], 2)}}` |
| `{{S.x}}` | bei einem System der Wert von x (mehrere Lösungen: `S[2].x`) |

Was **exakt** gelöst wird:

- lineare und quadratische Gleichungen (x² + x − 1 = 0: x = −1/2 ± 1/2 √5; keine Lösung: `L = {}`), auch mit
  Parametern (a x + b = 0: x = −b/a)
- Polynome mit rationalen Nullstellen jeden Grades (x⁴ − 5x² + 4 = 0: −2, −1, 1, 2); bleibt danach ein quadratischer
  Rest, auch dessen Lösungen
- Gleichungen mit Brüchen: 1/x = 2, x/(x − 1) = 2 – Nullstellen eines Nenners fallen weg ((x² − 1)/(x − 1) = 0: nur −1)
- Gleichungen, in denen x **einmal** vorkommt, Schritt für Schritt umgekehrt: x³ = 2 (∛2), x² = a (±√a), √x = 3,
  2^x = 8 (3), 4^x = 2 (1/2), e^x = 5 (ln 5), ln x = 2 (e²); was beim Quadrieren hinzukommt, wird geprüft und fällt weg
  (√x = −3: keine Lösung)
- lineare Gleichungssysteme mit beliebig vielen Variablen (Gauß, exakt mit Brüchen); auch keine oder unendlich viele
  Lösungen
- zwei Gleichungen, von denen eine in einer Variablen linear ist (y = x², y = x + 2: eingesetzt)

Sonst wird **mit Zahlen** gelöst: Polynome ab dem dritten Grad ohne rationale Nullstellen (x³ + x − 1 = 0:
0,6823278038), andere Gleichungen (cos x = x: 0,7390851332) – gesucht zwischen −100 und 100, auf 10 Stellen genau.

## Ableiten

`derive(t)` leitet nach der einen Variablen von t ab, `derive(t, x)` nach x (mit Parametern: `derive(a x^2, x)` = 2ax).
Für eine Funktion f aus `let` steht `f'(x)` für die Ableitung, `f''(x)` für die zweite; `f'(2)` ist ihr Wert bei 2.
Abgeleitet wird nach den Regeln – Summen, Faktoren (Produktregel), Potenzen und Verkettungen (Kettenregel), e^x, a^x,
ln, log, sin, cos, tan:

| Term | Ableitung |
|---|---|
| `x^3 - 2x` | 3x² − 2 |
| `(x^2 + 1)^3` | 6x(x² + 1)² |
| `sqrt(x)` | 1/(2√x) |
| `1/x` | −1/x² |
| `sin(2x)` | 2 cos(2x) |
| `e^(2x)` | 2e^(2x) |

Das Ergebnis wird zusammengefasst, aber nicht ausmultipliziert; `expand(f'(x))` multipliziert aus.

Eine Kurvendiskussion:

```markdown
::: let
a = random 2..4
f(x) = x^3 - a x^2
N = solve(f(x) = 0)
E = solve(f'(x) = 0)
:::

Nullstellen: ${{N}}$, $f'(x) = {{f'(x)}}$, $f''(x) = {{f''(x)}}$
Tiefpunkt $T({{E[2]}} | {{f(E[2])}})$
```

## Ausgabe mit `{{…}}`

| Ausdruck | Ergebnis (Beispiele) |
|---|---|
| `{{f(x)}}`, `{{f}}` | der Term der Funktion |
| `{{f(2)}}`, `{{z}}` | exakter Wert: `9`, `7/2`, `3 + sqrt(2)`, `pi/4` |
| `{{N(z)}}`, `{{N(z, 2)}}` | Dezimalzahl (bis zu 10 Stellen ohne Nullen am Ende; mit 2: gerundet auf 2 Stellen) |
| `{{expand(t)}}` | ausmultipliziert: 3x − 2(x + 1) → x − 2, (x + 1)² → x² + 2x + 1 |
| `{{simplify(t)}}` | dasselbe wie `expand` |
| `{{factor(t)}}` | als Produkt: Zahl davor, x^k, ein Faktor je rationaler Nullstelle (2x² − 8x + 6 → 2(x − 1)(x − 3), 4x² − 1 → (2x − 1)(2x + 1)); was keine rationalen Nullstellen hat, bleibt stehen (x² + 1) |
| `{{vertex(g(x))}}` | Scheitelpunktform a(x − d)² + e eines quadratischen Terms |
| `{{exact(…)}}` | eine Rechnung mit Zahlen exakt statt als Dezimalzahl |
| `{{table(f, -2..2)}}` | Wertetabelle (eine Markdown-Tabelle: Zeile x und Zeile f(x)); `{{table(f, 0..2, 1/2)}}` in Schritten von ½; statt `f` auch ein Term (`table(x^2, 0..3)`); steht allein in seiner Zeile |
| `{{ascii(t, mul)}}` | der Term mit allen Malzeichen (3 ⋅ x² − 2 ⋅ x + 1) – wenn Namen ineinanderlaufen; `point`: mit Dezimalpunkt statt Komma |

**Wie geschrieben wird** – wie in der Schule:

- die höchste Potenz zuerst: x² − 2x + 2; bei gleichem Grad das Einfache vor dem Zusammengesetzten: 3x − 2(x + 1)
- `-x` statt `-1x`, `2x` ohne Malpunkt (zwischen zwei Zahlen und an Namen aus mehreren Buchstaben ein Punkt)
- Brüche: `1/2 x^2`, `(x + 1)/(x - 1)`, `3/(2 x)`; Wurzeln so klein wie möglich: √8 = 2√2, √(1/2) = ½√2
- bekannte Werte: sin(π/6) = ½, cos(π/4) = ½√2, tan(π/3) = √3, ln(e²) = 2, log(1000) = 3
- Dezimalkomma: 2,5. Eingetippt wird ein Punkt (`0.5`)
- Ausdrücke werden zusammengefasst, aber nicht ausmultipliziert: Gleiche Terme werden addiert (3x + x = 4x), gleiche
  Faktoren zu Potenzen (x · x² = x³) – `2(x + 1)` bleibt stehen, bis `expand` es auflöst

## Grenzen (bisher)

- Integrieren kommt in einer späteren Stufe (`integrate`).
- Trigonometrische Gleichungen (sin x = 1/2) werden nur mit Zahlen gelöst, zwischen −100 und 100 – also mit vielen
  Lösungen; exakte Lösungen mit Periode gibt es nicht.
- Gerechnet wird mit Brüchen aus ganzen Zahlen beliebiger Größe (BigInteger): 2^100, (10^20 + 1) − 10^20 = 1 bleiben
  exakt; nur eine Zahl mit mehr als einer Million Stellen ist ein Fehler. Was nicht exakt geht (sin 1, `N(…)`), wird eine
  Dezimalzahl mit der Genauigkeit von double.
- Wurzeln aus negativen Zahlen (gerade Wurzeln) sind ein Fehler; ungerade gehen: `root(3, -8)` = −2.
- Variablen gelten als reell und, wo nötig, als positiv: √(x²) wird nicht zu |x|, x/x wird 1.
