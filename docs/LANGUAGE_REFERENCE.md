# ERA Language Reference

> **Applies to:** Today's `preview-0.2` compiler (`erac`) and EVM runtime (`era`). For step-by-step tutorials see [BEGINNERS_GUIDE.md](BEGINNERS_GUIDE.md), and for standard library APIs see [STDLIB_REFERENCE.md](STDLIB_REFERENCE.md).

Every code block below is a complete program verified with `.\era.cmd run`.

---

## 1. Program Structure, Comments, and `print`

- **Comments:** `// line comment` and `/* block comment */`.
- **Statement terminators:** End statements with `;` or a newline. Explicit `;` is always unambiguous.
- **Entry points:** Put `function main { ... }` inside any non-generic `type`, or at top level, or write top-level script statements directly.
- **`print`:** Lowercase `print` accepts one or more comma-separated values (joined by spaces) and appends a newline.

```era
// Line comment
/* Block comment */
type Greeter {
    function main {
        String name = "ERA";
        int year = 2027;
        print "Hello,", name, year;
        print "Target: " + name + " " + year;
    }
}
```

---

## 2. Types, Literals, and Conversions

Primitives are **lowercase**; object types, wrappers, and user `type` declarations are **Capitalized**.

| Type | Kind | Width / Values | Literal Example | Wrapper Alias |
|---|---|---|---|---|
| `byte` | Signed integer | 8-bit (`-128..127`) | `byte b = 42;` | `Byte` |
| `short` | Signed integer | 16-bit (`-32768..32767`) | `short s = 1000;` | `Short` |
| `int` | Signed integer | 32-bit | `42`, `-7` | `Integer` |
| `long` | Signed integer | 64-bit (`L` suffix) | `5000000000L` | `Long` |
| `float` | Floating-point | 32-bit (`f` suffix) | `0.75f` | `Float` |
| `double` | Floating-point | 64-bit (default decimal) | `3.14159` | `Double` |
| `bool` | Boolean | `true` / `false` | `true` | `Boolean` |
| `char` | Character | UTF-16 code unit | `'A'`, `'\n'`, `'\u0042'` | `Character` |
| `void` | Return-only | No return value | — | — |
| `String` | Immutable UTF-8 text | Reference (`null` allowed) | `"Hello"` | `String` |

- **Automatic widening:** `byte` → `short` → `int` → `long` → `double`, `int` → `float` → `double`, and `char` → `int`.
- **Explicit conversions:** Narrowing is rejected at compile time. Convert explicitly with `.toByte`, `.toShort`, `.toInt`, `.toLong`, `.toFloat`, `.toDouble`, `.toChar`, or `.toString` (parentheses `()` are optional on zero-argument methods).
- **Big numbers (`use Types`):** Arbitrary-precision `BigInt`, `BigDecimal`, and boxed `Number` live in `stdlib/types/types.era`.

```era
function main {
    byte b = 12;
    short s = b;
    int i = s;
    long big = 5000000000L;
    float ratio = 0.75f;
    double pi = 3.14159;
    bool ok = true;
    char grade = 'A';

    int truncated = pi.toInt;
    int parsed = Integer.parse("2027");
    bool isLetter = Character.isLetter(grade);

    print b, i, big, ratio, truncated, parsed, ok, grade, isLetter;
}
```

---

## 3. Variables, Constants, and User `type`s

- **Locals:** Write an explicit type (`int count = 0;`), let the compiler infer it (`city = "Chennai";`), or declare an explicit default-initialized variable (`int total;` defaults to `0`; `String label;` defaults to `null`).
- **`type` declarations:** Group fields, `const` or `static` type members (`const int START = 1;`, `static int count = 0;`), a constructor, and methods. Use `set field = expr;` to assign an instance field in constructors and methods; inside a constructor, `set field = param;` also infers parameter types from the matching fields.

```era
type Counter {
    const int START = 1;
    String label;
    int value;

    Counter using label and value {
        set label = label;
        set value = value;
    }

    function next returns int {
        set value = value + 1;
        return value;
    }

    function describe returns String {
        return label + "=" + value;
    }
}

function main {
    int explicitCount = Counter.START;
    inferredName = "hits";
    int defaultZero;

    Counter c = new Counter using inferredName and explicitCount;
    c.next();
    print c.describe, defaultZero;
}
```

---

## 4. Functions, Calling Styles, and Lambdas

- **Declaration:** `function <name> [using <Type> <param> [and|, <Type> <param>...]] [returns <Type>] [throws <Err>, ...] { ... }`
- **Calling styles** (all compile to the same call):
  - English-style: `add using 3 and 4;` (wrap nested `using` calls in parentheses: `print "Sum:", (add using 3 and 4);`)
  - Parentheses: `add(3, 4);`
  - Bare single-argument method call: `items.add "ERA";`
  - Zero-argument method call without `()`: `text.trim` or `text.trim()`
- **Callbacks and lambdas:** Pass named functions directly (`filter(isEven)`) or inline lambdas `(x) => x * 2`.

```era
use Stream

function add using int a and int b returns int {
    return a + b;
}

function isEven using int n returns bool {
    return n % 2 == 0;
}

function main {
    int s1 = add using 10 and 5;
    int s2 = add(10, 5);

    List of int doubled = Stream.range(1 to 6)
        .filter(isEven)
        .map((x) => x * 2)
        .toList();

    print s1, s2, doubled.size, doubled[0], doubled[2];
}
```

---

## 5. Control Flow: `if` / `else` and Ternary `? :`

- **Operators:** Arithmetic (`+`, `-`, `*`, `/`, `%`, `++`, `--`), comparisons (`==`, `!=`, `<`, `<=`, `>`, `>=`), short-circuit logical (`&&`, `||`, `!`), and ternary (`cond ? a : b`).
- Conditions do not require parentheses.

```era
function main {
    int score = 84;
    bool bonus = true;

    if score >= 90 {
        print "A";
    } else if score >= 75 && bonus {
        print "B+";
    } else {
        print "C";
    }

    String status = score >= 50 ? "Pass" : "Retry";
    print status;
}
```

---

## 6. Loops (Every Form)

All loop forms lower to the same bytecode. `for` and `while` are keywords; `from`, `to`, `until`, `step`, `each`, and `in` are contextual inside loop headers.

| Kind | Syntax | Notes |
|---|---|---|
| Counting (inclusive) | `loop [int\|long] i from a to b [step s] { }` | Includes `b`. End and `step` are evaluated once before the loop. |
| Counting (exclusive) | `loop [int\|long] i from a until b [step s] { }` | Stops before `b`. |
| Counting (alt. order) | `loop from [int\|long] i = a to\|until b [step s] { }` | Same semantics as `loop i from ...`. Countdown requires negative `step`; `step 0` is a compile error. |
| Each item in a list | `loop each [Type] x in items { }` | Iterates over any `List`. |
| Condition (`loop while`) | `loop while cond { }` | Repeats while `cond` is `true`. |
| Condition (`while`) | `while cond { }` | Same as `loop while`. |
| Condition (`loop`) | `loop cond { }` | Same as `while`. |
| Three-part (`for`) | `for init; cond; step { }` or `for (init; cond; step) { }` | Parentheses are optional. |
| Three-part (`loop`) | `loop init; cond; step { }` | Same as `for`. |

Use `break;` to exit the nearest loop and `continue;` to jump to the next iteration.

```era
function main {
    String out1 = "";
    loop i from 1 to 4 { out1 = out1 + i + " "; }

    String out2 = "";
    loop int i from 0 until 4 { out2 = out2 + i + " "; }

    String out3 = "";
    loop from i = 0 to 6 step 2 { out3 = out3 + i + " "; }

    String out4 = "";
    loop from int i = 6 to 0 step -3 { out4 = out4 + i + " "; }

    List of String names = ["Ada", "Linus", "Grace"];
    String out5 = "";
    loop each name in names { out5 = out5 + name + " "; }

    String out6 = "";
    loop each String name in names {
        if name == "Linus" { continue; }
        out6 = out6 + name + " ";
    }

    int w = 0;
    while w < 3 { w++; }
    loop while w < 5 { w++; }
    loop w < 7 { w++; }

    int sum = 0;
    for int i = 1; i <= 5; i++ {
        if i == 4 { break; }
        sum = sum + i;
    }
    for (int j = 0; j < 2; j++) { sum = sum + j; }
    loop int k = 0; k < 2; k++ { sum = sum + k; }

    print out1;
    print out2;
    print out3;
    print out4;
    print out5;
    print out6;
    print w, sum;
}
```

---

## 7. Lists and `of` Generics

Generic types accept both natural-English `of` / `and` syntax (`List of String`, `Map of Integer and String`) and angle brackets (`List<String>`, `Map<Integer, String>`).

- **Create:** `List of String xs = ["a", "b"];` or `List of String xs = new List;` or `new List of String`
- **Access & mutate:** `xs[i]`, `xs[i] = v`, `.get(i)`, `.set(i, v)`, `.add(v)`, `.insert(i, v)`, `.removeAt(i)`, `.clear()`
- **Inspect:** `.size` / `.length`, `.isEmpty`, `.indexOf(v)`, `.contains(v)`

```era
function main {
    List of String langs = ["ERA", "C"];
    langs.add "Rust";
    langs.insert using 1 and "Java";
    langs[2] = "C11";
    langs.removeAt(3);

    print langs.size, langs[0], langs[1], langs[2];
    print (langs.contains using "ERA"), (langs.indexOf using "C11");
}
```

---

## 8. Error Handling (`try` / `catch` / `finally` / `throw` / `throws` / `fail`)

Built-in error types live in `stdlib/errors/errors.era` (auto-loaded, or import explicitly with `use Errors`): `Error`, `Exception`, `RuntimeError`, `InvalidArgumentError`, `NullReferenceError`, `IndexOutOfBoundsError`, `ArithmeticError`, `StateError`, `IOError`, `NotFoundError`, `TimeoutError`, `ParseError`, and `NebulaError` (the legacy alias `SpaceError` remains supported for one release).

- Declare thrown error types on a function with `throws Type1, Type2`.
- Raise an error with `throw new SomeError("message");`, rethrow inside `catch` with bare `throw;`, or raise a quick message error with `fail "message";`.
- Catch with `catch ErrorType as e { }`, `catch ErrorType e { }`, or untyped `catch e { }`. `finally { }` always runs on normal exit, caught error, or `return`.

```era
use Errors

function parsePositive using String raw returns int throws ParseError, InvalidArgumentError {
    int n = Integer.parse(raw);
    if n <= 0 {
        throw new InvalidArgumentError("must be positive");
    }
    return n;
}

function rethrowDemo returns void throws StateError {
    try {
        throw new StateError("not ready");
    } catch StateError as se {
        print "rethrow:", se.getMessage();
        throw;
    }
}

function main {
    try {
        print parsePositive("-3");
    } catch ParseError as pe {
        print "parse:", pe.getMessage();
    } catch InvalidArgumentError as iae {
        print "arg:", iae.getMessage();
    } finally {
        print "cleanup";
    }

    try {
        fail "quick failure";
    } catch err {
        print "fail:", err.getMessage();
    }

    try {
        rethrowDemo();
    } catch Exception as ex {
        print "caught:", ex.getKind(), ex.getMessage();
    }
}
```

---

## 9. Modules (`use`)

Import standard library modules, Core EDK packages, Nebulae (packages) and their Stars (modules), or your own files with `use` at the top of a file:

- **Standard library:** `use System`, `use Math`, `use Io`, `use Collections`, `use Stream`, `use Time`, `use Errors`, `use Types`
- **Core EDK packages:** `use era.base`, `use era.data`, `use era.logging`, `use era.security`, `use era.compiler` (or specific files such as `use era.data.json`)
- **Nebulae (packages) and Stars (modules):** Load a Nebula into your project's Cosmos (environment) with `era load <name>`, then import a Star with `use` (for example `use EchoSpace` or `use NumPy`). Legacy `Space` commands and file names remain supported for one release with a one-line note.
- **Local modules:** Dotted path `use helpers.math` (resolves `helpers/math.era` or `helpers/math/math.era`) or relative file path `use "./utils.era"`

```era
use Math
use Collections
use era.data.json

function main {
    Map of String and Integer scores = new Map of String and Integer;
    scores.put using "Ada" and 98;

    JsonValue parsed = Json.parse("{\"ok\":true}");
    print Math.hypot(3, 4), scores.get("Ada"), parsed.isObject();
}
```

---

## 10. Reserved Future Keywords

The lexer reserves these 22 keywords for upcoming features (such as OOP in [OOP_PROPOSAL_2026-12-20.md](decisions/OOP_PROPOSAL_2026-12-20.md)) and rejects them as identifiers today:

`class`, `Class`, `extends`, `implements`, `interface`, `abstract`, `override`, `public`, `private`, `protected`, `super`, `enum`, `match`, `async`, `await`, `package`, `import`, `final`, `own`, `move`, `borrow`, `with`
