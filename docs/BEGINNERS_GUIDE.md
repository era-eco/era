# Learn ERA: Beginner-to-Builder Guide (`v0.3.0`)

Welcome to **ERA** — an independent, natural-language, class-based programming language built for clarity, compile-time safety, and readability. Whether ERA is your very first programming language or you already know Python, Java, or JavaScript, this guide walks you step by step from `Hello, ERA!` to writing multi-module, object-oriented data tools.

- **Website:** [era.aisdop.tech](https://era.aisdop.tech) · **Downloads:** [era.aisdop.tech/download.html](https://era.aisdop.tech/download.html) · **Cosmos Hub:** [era.aisdop.tech/hub.html](https://era.aisdop.tech/hub.html) · **Interactive Learn:** [era.aisdop.tech/learn.html](https://era.aisdop.tech/learn.html)

> **Every `era` code block in this guide is a complete, runnable program.** Copy any `era` block into a file such as `app.era`, check it with `era check --strict app.era`, and run it with `era run app.era`.

---

## Table of Contents

1. [Your First Program & CLI Workflow](#1-your-first-program--cli-workflow)
2. [Comments, Printing & Working with Text (`String`)](#2-comments-printing--working-with-text-string)
3. [Types, Variables, Safe Conversions & Big Numbers](#3-types-variables-safe-conversions--big-numbers)
4. [Operators & Decisions (`if` / `else` & Ternary `? :`)](#4-operators--decisions-if--else--ternary--)
5. [Loops (English-Style & Classic)](#5-loops-english-style--classic)
6. [Functions, Calling Styles, Callbacks & Lambdas](#6-functions-calling-styles-callbacks--lambdas)
7. [Collections (`List`, `Map`, `Set`, `StringMap`, `Stack`, `Deque`, `Optional`)](#7-collections-list-map-set-stringmap-stack-deque-optional)
8. [Creating Your Own `type` & Full Object-Oriented Programming](#8-creating-your-own-type--full-object-oriented-programming)
9. [Structured Error Handling (`try` / `catch` / `finally` / `throw` / `throws` / `fail`)](#9-structured-error-handling-try--catch--finally--throw--throws--fail)
10. [Catching Bugs Early: Guardian (`era check --strict`) & Runtime Hints](#10-catching-bugs-early-guardian-era-check---strict--runtime-hints)
11. [Practical Mini-Project: Files, CSV & JSON (`Io` + `era.data`)](#11-practical-mini-project-files-csv--json-io--eradata)
12. [Modules (`use`), Packages (Cosmos / Nebula / Star) & Troubleshooting Cheat Sheet](#12-modules-use-packages-cosmos--nebula--star--troubleshooting-cheat-sheet)

---

## 1. Your First Program & CLI Workflow

Every ERA source file ends with `.era`. Create `hello.era`:

```era
type Greeter {
    function main {
        print "Hello, ERA!";
    }
}
```

Check, compile, and run it from your terminal:

```bash
# 1. Compile to hello.erab and run (easy to remember, just like javac / java!)
erac hello.era
era hello

# 2. Or compile and run directly in one command
era hello.era

# 3. Check types and Guardian static safety rules (zero bytecode written)
era check --strict hello.era

# 4. Inspect installed ERA Development Kit (EDK) modules
era sdk
```

**Output:**

```text
Hello, ERA!
```

### Three Ways to Write an Entry Point

Pick whichever fits the size of your program:
1. **`function main` inside any `type`** (recommended for projects): put `function main { ... }` inside any non-generic `type` (for example `type Greeter` or `type OrderReport`). No mandatory class/file naming boilerplate is required.
2. **Top-level `function main`**: write `function main { ... }` directly at the top level of the file.
3. **Top-level script statements**: for quick scratch scripts, write statements like `print "Quick test!";` straight at top level without any wrapper at all.

---

## 2. Comments, Printing & Working with Text (`String`)

- **Comments:** `// single-line comment` and `/* multi-line block comment */`.
- **Statement endings:** End statements with `;` or a line break (`;` is always explicit and unambiguous).
- **Multi-value `print`:** Separate values with `,` and ERA prints them separated by single spaces, followed by a newline.
- **Joining text with `+`:** When either side of `+` is a `String`, ERA automatically formats numbers, booleans, enums, and objects (using their `toString()` method) as text.

```era
function main {
    // Multi-argument print joins items with spaces
    String student = "Asha";
    int roll = 101;
    print "Student:", student, "Roll:", roll;

    /* String concatenation with + and built-in String methods */
    String raw = "  era language  ";
    String clean = raw.trim();
    String upper = clean.toUpperCase();
    bool hasEra = clean.contains("era");

    print "Badge: " + student + " #" + roll;
    print "Trimmed:", clean, "| Length:", clean.length, "| Upper:", upper, "| Has 'era':", hasEra;
}
```

**Output:**

```text
Student: Asha Roll: 101
Badge: Asha #101
Trimmed: era language | Length: 12 | Upper: ERA LANGUAGE | Has 'era': true
```

---

## 3. Types, Variables, Safe Conversions & Big Numbers

### Naming Rule: Lowercase Primitives vs. Capitalized Object Types

ERA uses a simple visual rule so you always know whether a type is a value primitive or an object:
- **Primitives are lowercase:** `byte`, `short`, `int`, `long`, `float`, `double`, `bool`, `char` (plus `void` for functions returning no value).
- **Objects, collections & user types are Capitalized:** `String`, `List`, `Map`, `Set`, `BigInt`, `BigDecimal`, wrapper aliases (`Byte`, `Short`, `Integer`, `Long`, `Float`, `Double`, `Boolean`, `Character`), and any `type` you define.

| Type | Width / Meaning | Example Literal | Wrapper Alias (for Generics & Helpers) |
|---|---|---|---|
| `byte` | 8-bit signed integer (`-128` to `127`) | `byte b = 25;` | `Byte` |
| `short` | 16-bit signed integer (`-32,768` to `32,767`) | `short s = 1200;` | `Short` |
| `int` | 32-bit signed integer (`-2,147,483,648` to `2,147,483,647`) | `42`, `-7` | `Integer` |
| `long` | 64-bit signed integer (ends with `L`) | `8000000000L` | `Long` |
| `float` | 32-bit floating-point (ends with `f`) | `0.75f`, `3.5f` | `Float` |
| `double` | 64-bit floating-point (default decimal) | `3.14159` | `Double` |
| `bool` | Boolean truth value | `true`, `false` | `Boolean` |
| `char` | Single character (single quotes) | `'A'`, `'\n'` | `Character` |
| `String` | Immutable UTF-8 text | `"Hello ERA"` | `String` |
| `void` | Function returns no value | — | — |

### Variables, Type Inference & Conversions

- Write an explicit type (`int count = 10;`) or let ERA infer the type on first assignment (`city = "Chennai";`).
- **Safe widening is automatic:** `byte` → `short` → `int` → `long` → `double`, `int` → `float` → `double`, and `char` → `int`.
- **Narrowing is never silent:** Converting `double` → `int` or `String` → `int` can lose precision or fail, so you call an explicit conversion method (`.toInt`, `.toLong`, `.toFloat`, `.toDouble`, `.toByte`, `.toShort`, `.toChar`, `.toString`, `Convert.parseInt`, or `Convert.tryParseInt`). Zero-argument methods can omit `()`.

```era
use System

function main {
    byte small = 12;
    int widened = small;                 // automatic widening: byte -> int
    city = "Chennai";                    // inferred as String
    char grade = 'A';

    double average = 89.75;
    int truncated = average.toInt;       // explicit narrowing -> 89 (parentheses optional)

    int year = Convert.parseInt("2027");
    int safeFallback = Convert.tryParseInt("not-a-number", 0);

    print widened, city, grade, truncated, year, safeFallback;
}
```

### Exact Arbitrary-Precision Math (`BigInt` & `BigDecimal`)

For huge integers beyond 64 bits or exact money/decimal math with zero floating-point drift, import `use Types`:

```era
use Types

function main {
    BigInt twoPow64 = BigInt.ofInt(2).pow(64);
    BigDecimal exactSum = BigDecimal.of("0.1").add(BigDecimal.of("0.2"));
    BigDecimal unitPrice = BigDecimal.of("19.95");
    BigDecimal total = unitPrice.multiply(BigDecimal.ofInt(3));

    print "2^64:", twoPow64.toString();
    print "0.1 + 0.2:", exactSum.toString(), "| 3 x 19.95:", total.toString();
}
```

---

## 4. Operators & Decisions (`if` / `else` & Ternary `? :`)

- **Arithmetic:** `+`, `-`, `*`, `/`, `%` (remainder), `++`, `--`
- **Comparison:** `==`, `!=`, `<`, `<=`, `>`, `>=`
- **Logical (short-circuit):** `&&` (and), `||` (or), `!` (not)
- **Conditions:** No parentheses are needed around `if` conditions.

```era
function main {
    int marks = 86;
    bool submittedProject = true;

    if marks >= 90 {
        print "Grade: A";
    } else if marks >= 75 && submittedProject {
        print "Grade: B+";
    } else {
        print "Grade: Keep practicing";
    }

    String status = marks >= 50 ? "Pass" : "Retry";
    print "Result:", status;
}
```

---

## 5. Loops (English-Style & Classic)

ERA supports both natural-English loops and classic C/Java-style loops — they compile to identical bytecode, so write whichever reads clearest.

- **`to` vs. `until`:** `to` **includes** the end number; `until` stops **before** the end number.
- **`step`:** Customizes the increment. Counting down requires a negative `step` (such as `step -2`); `step 0` is rejected at compile time.
- **`loop each`:** Steps through every item in any `List`.
- **`break` and `continue`:** `break;` exits the loop early; `continue;` skips to the next iteration.

```era
function main {
    // 1. Inclusive counting ('to') and exclusive counting ('until')
    String a = "";
    loop i from 1 to 5 { a = a + i + " "; }

    String b = "";
    loop int i from 0 until 5 { b = b + i + " "; }

    // 2. Custom positive and negative steps
    String evens = "";
    loop from i = 0 to 8 step 2 { evens = evens + i + " "; }

    String countdown = "";
    loop i from 9 to 3 step -3 { countdown = countdown + i + " "; }

    // 3. Iterating over a List
    List of String tools = ["erac", "era", "ude"];
    String joined = "";
    loop each tool in tools {
        joined = joined + tool + " ";
    }

    // 4. While and classic three-part for loop
    int n = 1;
    while n < 8 { n = n * 2; }

    int sumOdd = 0;
    for int k = 1; k <= 6; k++ {
        if k % 2 == 0 { continue; }
        sumOdd = sumOdd + k;
    }

    print "1 to 5:   ", a;
    print "0 until 5:", b;
    print "Evens:    ", evens;
    print "Countdown:", countdown;
    print "Tools:    ", joined;
    print "Power:", n, "| Odd sum:", sumOdd;
}
```

### Quick Comparison Across Languages

| Goal | ERA | Java | Python |
|---|---|---|---|
| Count `0 .. n-1` | `loop i from 0 until n` | `for (int i = 0; i < n; i++)` | `for i in range(n):` |
| Count `1 .. n` | `loop i from 1 to n` | `for (int i = 1; i <= n; i++)` | `for i in range(1, n + 1):` |
| Each list item | `loop each x in items` | `for (var x : items)` | `for x in items:` |
| Condition loop | `while ready` | `while (ready)` | `while ready:` |

---

## 6. Functions, Calling Styles, Callbacks & Lambdas

### Declaring & Calling Functions

Declare functions with `function <name> using <Type> <param> and <Type> <param> returns <ReturnType>`. You can call any function with either English `using ... and ...` syntax or standard `(a, b)` parentheses:

```era
function formatGreeting using String name and int year returns String {
    return "Welcome " + name + " to ERA " + year;
}

function main {
    // English calling style
    String msg1 = formatGreeting using "Kavya" and 2027;

    // Parentheses calling style (identical bytecode)
    String msg2 = formatGreeting("Rohan", 2027);

    print msg1;
    print msg2;
}
```

> **Tip for nesting `using` calls:** A `using` call reads arguments to the end of the statement. When placing a `using` call inside another expression or multi-item `print`, wrap it in parentheses: `print "Result:", (formatGreeting using "Kavya" and 2027);` — or use `formatGreeting("Kavya", 2027)`.

### Callbacks, Lambdas (`=>`) & `Stream` Pipelines

Pass named functions directly (`filter(isEven)`) or write concise inline lambdas (`(x) => x * 10`):

```era
use Stream

function isEven using int n returns bool {
    return n % 2 == 0;
}

function main {
    List of int tens = Stream.range(1 to 6)
        .filter(isEven)
        .map((x) => x * 10)
        .toList();

    print "Count:", tens.size, "| Items:", tens[0], tens[1], tens[2];
}
```

---

## 7. Collections (`List`, `Map`, `Set`, `StringMap`, `Stack`, `Deque`, `Optional`)

ERA supports natural-English generic types (`List of String`, `Map of String and Integer`, `Optional of String`) as well as angle brackets (`List<String>`, `Map<String, Integer>`).

```era
use Collections

function findNickname using Map of String and String directory and String user returns Optional of String {
    if directory.containsKey(user) {
        return Optional.of(directory.get(user));
    }
    return Optional.empty<String>();
}

function main {
    // 1. List with bracket literals, indexing, and bare single-arg .add
    List of String tasks = ["design", "compile"];
    tasks.add "ship";
    tasks[0] = "architect";
    print "Tasks:", tasks.size, tasks[0], tasks[1], tasks[2];

    // 2. Map (key -> value) and Set (unique items)
    Map of String and String nicknames = new Map of String and String;
    nicknames.put using "asha" and "Ace";
    nicknames.put using "ravi" and "Rocket";

    Set of String tags = new Set of String;
    tags.add "era";
    tags.add "safe";
    tags.add "era"; // duplicate ignored

    // 3. StringMap (fast String-keyed map) and Stack (LIFO)
    StringMap<int> counts = new StringMap<int>();
    counts.put("orders", 5);

    Stack<int> history = new Stack<int>();
    history.push(10);
    history.push(20);

    // 4. Safe missing-value lookup with Optional
    Optional of String found = findNickname(nicknames, "asha");
    Optional of String missing = findNickname(nicknames, "nobody");

    print "Unique tags:", tags.size, "| Orders:", counts.get("orders"), "| Top stack:", history.pop();
    print "Found asha:", found.isPresent(), found.get(), "| Found nobody:", missing.isPresent();
}
```

---

## 8. Creating Your Own `type` & Full Object-Oriented Programming

### A. Classes (`type`), Constructors, Visibility & `toString()`

- Group state and behavior inside `type Name { ... }`.
- Control access with `public`, `private`, and `protected` (`const` and `static` are also supported for type-level constants and shared members).
- Use `set field = value;` to assign instance fields. Inside a constructor, writing `set field = param;` lets ERA infer constructor parameter types automatically from your fields.
- Implement `function toString returns String` so `print obj` and `"Label: " + obj` format your object cleanly.

```era
type BankAccount {
    const double MIN_DEPOSIT = 1.0;
    private String owner;
    private double balance;

    public BankAccount using owner and balance {
        set owner = owner;
        set balance = balance;
    }

    public function deposit using double amount returns void {
        if amount >= BankAccount.MIN_DEPOSIT {
            set balance = balance + amount;
        }
    }

    public function getBalance returns double {
        return balance;
    }

    public function toString returns String {
        return "Account(" + owner + ": $" + balance + ")";
    }
}

function main {
    BankAccount acct = new BankAccount using "Asha" and 100.0;
    acct.deposit(55.5);
    print acct, "| Numeric balance:", acct.getBalance();
}
```

### B. Interfaces, Enums, `extends` Inheritance, `abstract` & `final`

- **Contracts:** Declare `interface Name { ... }` and implement one or more with `implements A, B`.
- **Single inheritance:** Extend a base class with `extends Base`, chain base constructors with `super using ...;`, override virtual methods with `override function ...`, and call the base method via `super.method()`.
- **`abstract` & `final`:** Prevent direct instantiation of base blueprints with `abstract type` / `abstract function`, and lock classes or methods against overriding with `final`.
- **Runtime type checks:** Check types safely with `x is SubType` and cast with `x as SubType`.

```era
enum Priority { Low, Normal, High }

interface Describable {
    function summary returns String;
}

abstract type Ticket implements Describable {
    protected String title;
    protected Priority priority;

    public Ticket using String title and Priority priority {
        set title = title;
        set priority = priority;
    }

    public abstract function slaHours returns int;

    public final function summary returns String {
        return "[" + priority.name + "] " + title + " (SLA " + slaHours() + "h)";
    }
}

final type BugTicket extends Ticket {
    private int severity;

    public BugTicket using String title, Priority priority and int severity {
        super using title and priority;
        set severity = severity;
    }

    public override function slaHours returns int {
        return severity >= 3 ? 4 : 24;
    }

    public function getSeverity returns int {
        return severity;
    }
}

function main {
    Ticket t = new BugTicket using "CSV parser edge case", Priority.High and 3;
    print t.summary();

    if t is BugTicket {
        BugTicket bug = t as BugTicket;
        print "Verified BugTicket severity:", bug.getSeverity();
    }
}
```

### C. Pattern Matching (`match`) & Generic Constraints (`where T is ...`)

- **`match` expressions:** Match cleanly against `enum` values (the compiler checks exhaustiveness and tells you if you forgot a case!), runtime types (`Circle c -> ...`), or literals (`1 -> ...`, `_ -> ...`).
- **Bounded generics:** Restrict type parameters with `where T is InterfaceOrBase`.

```era
enum Light { Red, Yellow, Green }

interface Measurable {
    function area returns double;
}

type Circle implements Measurable {
    double r;
    Circle using double r { set r = r; }
    function area returns double { return 3.14 * r * r; }
}

type Square implements Measurable {
    double side;
    Square using double side { set side = side; }
    function area returns double { return side * side; }
}

type MetricsBox of T where T is Measurable {
    T shape;
    MetricsBox using T shape { set shape = shape; }
    function scaledArea using double factor returns double {
        return shape.area() * factor;
    }
}

function describeShape using Measurable m returns String {
    return match m {
        Circle c -> "circle r=" + c.r,
        Square s -> "square side=" + s.side,
        _ -> "unknown"
    };
}

function main {
    Light signal = Light.Green;
    String instruction = match signal {
        Red -> "stop",
        Yellow -> "slow",
        Green -> "go"
    };

    Circle c = new Circle(2.0);
    Square sq = new Square(3.0);
    MetricsBox of Square box = new MetricsBox of Square using sq;

    print "Signal:", instruction;
    print describeShape(c), "|", describeShape(sq), "| Scaled square:", box.scaledArea(2.0);
}
```

---

## 9. Structured Error Handling (`try` / `catch` / `finally` / `throw` / `throws` / `fail`)

ERA includes a built-in error hierarchy (`Error`, `Exception`, `RuntimeError`, `ParseError`, `InvalidArgumentError`, `NullReferenceError`, `IndexOutOfBoundsError`, `ArithmeticError`, `StateError`, `IOError`, `NotFoundError`, `TimeoutError`, `NebulaError`) and lets you define your own error types too.

- Annotate functions that raise checked/documented errors with `throws ErrorA, ErrorB`.
- Throw typed errors with `throw new InvalidArgumentError("reason");` or quick message errors with `fail "reason";`.
- Recover in `catch ErrorType as err { ... }`; cleanup code in `finally { ... }` runs whether an error occurred or not.

```era
use System
use Errors

function parseDiscountPercent using String raw returns int throws ParseError, InvalidArgumentError {
    int pct = Integer.parse(raw.trim());
    if pct < 0 || pct > 90 {
        throw new InvalidArgumentError("Discount must be between 0 and 90, got " + pct);
    }
    return pct;
}

function main {
    List of String coupons = ["15", "bad", "95"];

    loop each raw in coupons {
        try {
            int pct = parseDiscountPercent(raw);
            print "Applied discount:", pct + "%";
        } catch ParseError as pe {
            print "Invalid number '" + raw + "':", pe.getMessage();
        } catch InvalidArgumentError as iae {
            print "Rejected '" + raw + "':", iae.getMessage();
        } finally {
            print "Checked coupon:", raw;
        }
    }
}
```

---

## 10. Catching Bugs Early: Guardian (`era check --strict`) & Runtime Hints

### Static Safety with Guardian

Before running your program, run **Guardian**:

```bash
era check my_app.era           # reports errors + warnings
era check --strict my_app.era  # treats warnings as failures (great for CI and clean projects)
era watch my_app.era           # re-checks automatically every time you save the file
```

Guardian catches:
- **Hard errors (never suppressible):** dividing by literal `0` (`division-by-zero`), negative literal list index (`negative-list-index`).
- **Flow-sensitive warnings:** `possibly-null` (narrowed automatically after `if x != null`), `possible-division-by-zero` (narrowed after `if denom != 0`), `possible-list-out-of-range`, `unused-variable`, `unreachable-code`, and `infinite-loop`.

Notice how guarding a nullable object or zero divisor satisfies Guardian cleanly, and how `// guardian: ignore <code-name>` silences an intentional warning on a specific line:

```era
type Config {
    String host = "localhost";
}

function main {
    Config cfg = new Config;
    if cfg != null {
        print "Host:", cfg.host;
    }

    int divisor = 4;
    if divisor != 0 {
        print "Ratio:", 100 / divisor;
    }

    int placeholder = 42; // guardian: ignore unused-variable kept for demonstration
}
```

### Reading ERA Runtime Error Messages

If an unexpected runtime bug happens (like an out-of-range list index or invalid integer in a CSV file), ERA shows the exact file, line number, source line, call stack, and a plain-English `Hint:`:

```text
era: runtime error in parse.era:8
     8 |     int units = Convert.parseInt(rawUnits);
Invalid integer string: 'abc'.
Call stack:
  at main (parse.era:8)
Hint: Check that the value contains only digits and an optional leading sign before converting it to an integer.
```

---

## 11. Practical Mini-Project: Files, CSV & JSON (`Io` + `era.data`)

The **ERA Development Kit (EDK)** ships pure-ERA modules for real local automation out of the box (`era.base`, `era.data`, `era.logging`, `era.security`, `era.compiler`). Here is a complete, self-contained mini-project that writes a sample CSV file, reads a JSON configuration, computes total revenue and the top-selling product, and cleans up its temporary file:

```era
use System
use Io
use era.data

function formatUsd using int totalCents returns String {
    int dollars = totalCents / 100;
    int cents = totalCents % 100;
    if cents < 10 {
        return "$" + dollars + ".0" + cents;
    }
    return "$" + dollars + "." + cents;
}

function main {
    // 1. Parse JSON settings
    JsonValue settings = Json.parse("{\"store\":\"AISDOP Campus Shop\",\"minUnits\":3}");
    String storeName = settings.get("store").asString();
    int minUnits = settings.get("minUnits").asInt();

    // 2. Write a sample CSV file to disk and read it back
    String csvPath = "era_guide_sample_orders.csv";
    String sampleCsv =
        "product,units,price_cents\n" +
        "Notebook,12,450\n" +
        "Pen,2,150\n" +
        "Backpack,4,3200\n";
    File.writeText(csvPath, sampleCsv);

    try {
        List of List of String rows = Csv.parse(File.readText(csvPath));

        int keptRows = 0;
        int totalCents = 0;
        String topProduct = "none";
        int topCents = -1;

        // Row 0 is the header, so start at row 1
        loop int i from 1 until rows.size {
            List of String row = rows[i];
            if row.size >= 3 {
                String product = row[0];
                int units = Convert.parseInt(row[1]);
                int priceCents = Convert.parseInt(row[2]);

                if units >= minUnits {
                    int lineCents = units * priceCents;
                    keptRows = keptRows + 1;
                    totalCents = totalCents + lineCents;
                    if lineCents > topCents {
                        topCents = lineCents;
                        topProduct = product;
                    }
                }
            }
        }

        print "Store:", storeName;
        print "Qualifying rows:", keptRows, "| Revenue:", formatUsd(totalCents);
        print "Top product:", topProduct, "(" + formatUsd(topCents) + ")";
    } finally {
        if File.exists(csvPath) {
            File.delete(csvPath);
        }
    }
}
```

**Output:**

```text
Store: AISDOP Campus Shop
Qualifying rows: 2 | Revenue: $182.00
Top product: Backpack ($128.00)
```

---

## 12. Modules (`use`), Packages (Cosmos / Nebula / Star) & Troubleshooting Cheat Sheet

### Organizing Multi-File Projects with `use`

Put `use` imports at the top of your `.era` file:

```text
use System               // Built-in standard library (System, Math, Io, Collections, Stream, Time, Errors, Types)
use era.data             // Core EDK package (era.base, era.data, era.logging, era.security, era.compiler)
use era.data.json        // Specific file inside an EDK package
use helpers.billing      // Your own local file: helpers/billing.era (or helpers/billing/billing.era)
use "./utils.era"        // Explicit relative file path
```

### External Packages: Cosmos, Nebulae & Stars

ERA keeps its core compiler and standard library small while isolating heavy numerical, data-science, and native C/C++ libraries into on-demand packages:
- **Cosmos:** Your project's package environment & lockfile manager (`era cosmos ...`).
- **Nebula:** A versioned package (for example `num.numpy`, `data.pandas`, `viz.matplotlib`, `space.echo`).
- **Star:** The module name you import inside `.era` code after loading a Nebula (for example `use NumPy` or `use EchoSpace`).

```bash
# Load a bundled Nebula into your project's Cosmos
era load num.numpy --from nebulae/num.numpy

# Run an ERA program that uses it (on Linux/macOS bundles, num.numpy runs native offline OpenBLAS/LAPACKE)
era run examples/nebula_openblas.era
```

### Choose an import name for your project

In the current source preview, run these commands once from your project directory.

```sh
era load pandas as pd
era load router as api
```

Save the following as `report.era`. Each file that needs a package can use its short name.

```era
use pd
use api

function main {
    print Pandas.parseCsvRows("name\nERA").size;
    RouterApp app = Router.app("Demo", "1");
    app.getFn("/health", (req) => Router.okJson("{}"));
    print app.dispatch("GET", "/health", "").status();
}
```

Run `era run report.era`. It prints `2` for the header and data row, then `200` for the in-process request. ERA Router opens no network port.

`pd` already ships as a shorthand for `data.pandas`. To choose your own name, run `era load pandas as sales` and write `use sales`. Only the import name changes. Exported types keep their names, so calls still use `Pandas` and `Router`. You can also use `era load router` and `use Router`.

Cosmos remembers these names in `.space/cosmos/cosmos.json`. Each `as` command accepts one package and one name. Other projects keep their own choices. Unloading the package removes all its project aliases.

### Beginner Troubleshooting Cheat Sheet

| Common Mistake | What `erac` Says | Quick Fix |
|---|---|---|
| `class Car { ... }` | `Keyword 'class' is reserved for future use` | Write `type Car { ... }` |
| `string s = "hi";` | `Non-primitive/type name must use 'String' (not 'string')` | Capitalize `String` |
| `boolean ok = true;` | `Non-primitive/type name must use 'bool' (not 'boolean')` | Use `bool` (or `Boolean`) |
| `Print "hi";` | `Unknown statement 'Print' — did you mean lowercase 'print'?` | Use lowercase `print` |
| `int big = 3000000000;` | `Integer literal '3000000000' is out of range for 32-bit int ... use '3000000000L' for long` | Use `long big = 3000000000L;` |
| `int n = 3.9;` | `Expected a 'int' value, but got 'double'` | Convert explicitly: `int n = (3.9).toInt;` |
| `this.name = name;` inside a `type` | Unassigned field or unknown `this.field` | Assign instance fields with `set name = name;` |
| `loop int i = 0 until 5` | `To count with 'until', write 'loop int i from <start> until <end>'` | Write `loop int i from 0 until 5 { ... }` |
| `loop i from 10 to 1 { ... }` | Countdown loop requires a negative `step` | Add `step -1`: `loop i from 10 to 1 step -1 { ... }` |
| Nesting `using` without `()` | `Use parentheses when nesting a 'using' call` | Write `f using (g using x) and y` or `f(g(x), y)` |

---

## Where to Go Next

- **Syntax Quick-Lookup:** [LANGUAGE_REFERENCE.md](LANGUAGE_REFERENCE.md) — concise grammar tables and reference programs for every language construct.
- **Standard Library & EDK APIs:** [STDLIB_REFERENCE.md](STDLIB_REFERENCE.md) — full method listings for `String`, `List`, `Map`, `Math`, `File`, `Stream`, `DateTime`, and EDK modules.
- **How ERA Works Under the Hood:** [ARCHITECTURE_INCH_BY_INCH.md](ARCHITECTURE_INCH_BY_INCH.md) — trace `.era` source code through lexing, parsing, semantic analysis, `.erab` bytecode, and VM execution.
