# ERA Beginner's Guide (Zero to Hero — `v0.2.0`)

Welcome to **ERA** — a natural-language, class-based programming language built for clarity, safety, and readability. Whether this is your very first programming language or you are coming from Java or Python, this guide walks you from your first line of code to building clean multi-file programs.

> **Version note (`v0.2.0`):** ERA `0.2.0` uses the `v0.2.0` type system (`int`, `long`, `float`, `double`, `bool`, `String`, `void`), readable `of` generics, and `Collections` wrappers. Standard library modules marked with `use ...` are documented to match the `v0.2.0` stdlib specification (verified together at the Wave 2 integration gate).

---

## 1. Running Your First ERA Program (`Hello, ERA!`)

Every ERA program lives in a `.era` file. You can put `function main` inside any `type` — no special `Application` boilerplate is required!

Create `hello.era`:

```era
type Greeter {
    function main {
        print "Hello, ERA!";
    }
}
```

Run it in one command with `era`:

```bash
era run hello.era
```

Or on Windows using the repository wrapper:

```powershell
.\era.cmd run hello.era
```

**Output:**

```text
Hello, ERA!
```

### How ERA Finds Your Entry Point

- **`function main` inside any `type`:** Put `function main { ... }` inside any non-generic `type` (like `type Greeter`, `type Program`, or `type StudentApp`). It must take 0 arguments, and a program can define at most one `main`.
- **Top-level `function main`:** You can also write `function main { ... }` outside any `type`.
- **Top-level script statements:** For tiny scratch programs, you can even write `print "Hi!";` directly at top level without a `main` function (if both top-level statements and `function main` exist, top-level statements run first and then call `main()`).

---

## 2. Printing & Joining Text

Use lowercase `print` to show output on the screen.

### Printing Multiple Values (`print a, b, c;`)

Separate values with commas `,` and ERA automatically joins them with single spaces:

```era
function main {
    String name = "Asha";
    int roll = 101;
    print "Student:", name, roll;
}
```

**Output:**

```text
Student: Asha 101
```

### Joining Text with `+`

When either side of `+` is a `String`, ERA converts the other side (numbers, booleans, or objects with a `toString` method) to text automatically:

```era
function main {
    String name = "Asha";
    int roll = 101;
    String badge = "Hello " + name + " #" + roll;
    print badge;
}
```

**Output:**

```text
Hello Asha #101
```

---

## 3. Types: Primitives vs. Capitalized Types

ERA follows a clear naming rule inspired by Java:
- **Primitives are lowercase:** `int`, `long`, `float`, `double`, `bool` (plus `void` for functions that return nothing).
- **Non-primitives (objects & libraries) are Capitalized:** `String`, `List`, `Map`, `Set`, `Collections`, wrapper aliases (`Integer`, `Long`, `Float`, `Double`, `Boolean`), and any `type` you create (such as `Student`).

| Type | Kind | What It Holds | Example Literal |
|---|---|---|---|
| `int` | 32-bit signed integer | Whole numbers (`-2,147,483,648` to `2,147,483,647`) | `42`, `-7` |
| `long` | 64-bit signed integer | Very large whole numbers (ends with `L`) | `8000000000L` |
| `float` | 32-bit decimal | Single-precision decimal (ends with `f`) | `3.5f`, `0.75f` |
| `double` | 64-bit decimal | High-precision decimal (default for decimals) | `3.14159` |
| `bool` | Boolean | Truth values | `true`, `false` |
| `String` | Capitalized text object | Immutable UTF-8 text | `"Hello ERA"` |
| `void` | Return-only marker | Means "this function returns no value" | — |

> **Java-style wrapper names:** Inside type annotations and generic types like `Map of Integer and String` or `List of Double`, you can write `Integer`, `Long`, `Float`, `Double`, and `Boolean` (they map directly to `int`, `long`, `float`, `double`, and `bool`).

---

## 4. Variables, Inference & Safe Conversions

### Declaring Variables

You can write an explicit type, omit the type on first assignment (type inference), or declare an uninitialized variable with an explicit type:

```era
function main {
    int count = 10;          // explicit type
    double price = 19.99;    // explicit type
    city = "Chennai";        // inferred as String from "Chennai"
    score = 95;              // inferred as int from 95

    int total;               // defaults to 0
    String label;            // defaults to null
    print count, price, city, score, total;
}
```

### Semicolons & Line Breaks

Statements can end with `;` or a newline — whichever reads best in your project (explicit `;` is always safe and unambiguous).

### Safe Widening vs. Explicit Conversions

ERA automatically widens smaller numbers into larger ones when no data is lost:
- `int` → `long`, `float`, `double`
- `long` → `double`
- `float` → `double`

ERA **never** silently narrows a wider type (for example `double` → `int` or `long` → `int`), because that can lose digits. Instead, use ERA's built-in conversion helpers (parentheses `()` are optional on zero-argument methods):

```era
function main {
    int apples = 5;
    double exact = apples;         // automatic widening: int -> double

    double average = 89.7;
    int whole = average.toInt();   // explicit conversion -> 89
    long big = average.toLong;     // parentheses optional -> 89L

    String raw = "2027";
    int year = raw.toInt;          // String -> int (2027)
    double ratio = "0.85".toDouble();

    String msg = apples.toString;  // "5"
    print exact, whole, big, year, ratio, msg;
}
```

Available conversion methods on numbers and `String`:
`.toInt`, `.toLong`, `.toFloat`, `.toDouble`, `.toString` (plus `.toString` on `bool`).

---

## 5. Decisions & Loops

### `if / else if / else` and Ternary `? :`

```era
function main {
    int marks = 86;

    if marks >= 90 {
        print "Grade A";
    } else if marks >= 75 {
        print "Grade B";
    } else {
        print "Keep practicing";
    }

    String status = marks >= 50 ? "Pass" : "Retry";
    print "Status:", status;
}
```

### Loops

ERA gives every kind of loop an English-style form and the classic form you will meet in Java, C, and JavaScript. Both compile to the same thing, so pick whichever reads best.

> These forms arrive in the next preview release. `0.3.0` supports `loop cond { }` and `loop int i = 0; i < n; i++ { }`.

**Counting.** `to` includes the end; `until` stops just before it. `step` changes how much the counter moves each time; the end and the step are worked out once, before the loop starts.

```era
function main {
    loop i from 1 to 5 { print i; }                // 1 2 3 4 5
    loop int i from 0 until 5 { print i; }         // 0 1 2 3 4
    loop from i = 0 to 10 step 2 { print i; }      // 0 2 4 6 8 10
    loop i from 10 to 1 step -3 { print i; }       // 10 7 4 1
}
```

Counting down needs a negative `step`; `loop i from 10 to 1` without one is a compile error, and so is `step 0`.

**Every item in a list.**

```era
function main {
    List of String names = new List;
    names.add using "Ada";
    names.add using "Lin";

    loop each name in names {
        print name;
    }
    loop each String name in names { print name; }   // with an explicit type
}
```

`loop each` works on any `List`.

**While a condition is true.** All three lines mean the same thing:

```era
function main {
    int n = 0;
    loop while n < 3 { n++; }
    while n < 6 { n++; }
    loop n < 9 { n++; }
    print n;   // 9
}
```

**Classic three-part loop.** Parentheses are optional:

```era
function main {
    int sum = 0;
    for (int i = 1; i <= 6; i++) {
        if i == 3 {
            continue;    // skip 3
        }
        if i == 6 {
            break;       // stop before 6
        }
        sum = sum + i;
    }
    print "Sum:", sum;   // 1 + 2 + 4 + 5 = 12

    for int i = 0; i < 2; i++ { print i; }
    loop int i = 0; i < 2; i++ { print i; }
}
```

| ERA | Java | Python |
|---|---|---|
| `loop i from 0 until n` | `for (int i = 0; i < n; i++)` | `for i in range(0, n):` |
| `loop i from 1 to n` | `for (int i = 1; i <= n; i++)` | `for i in range(1, n + 1):` |
| `loop each x in items` | `for (var x : items)` | `for x in items:` |
| `while ok` | `while (ok)` | `while ok:` |

`for` and `while` are keywords, so they cannot be variable names. `from`, `to`, `until`, `step`, `each`, and `in` are only special inside a loop header.

---

## 6. Readable Functions, `using`, and `type` Constructors

ERA is designed so functions read like plain English sentences.

### Declaring & Calling Functions

```era
function greet using String name and int year returns String {
    return "Welcome " + name + " to ERA " + year;
}

function main {
    // Readable 'using ... and ...' style
    msg1 = greet using "Kavya" and 2027;
    print msg1;

    // Classic parentheses style (means the exact same thing!)
    msg2 = greet("Kavya", 2027);
    print msg2;
}
```

> **One important rule about `using`:** A `using` call consumes arguments up to the end of the current statement. If you want to embed a `using` call *inside* another `using` call or inside a multi-argument `print a, b;`, either store it in a variable first (`first = names.get using 0;`) or wrap it in parentheses: `print "Item:", (names.get using 0);`.

### Creating Your Own `type` (Classes & Constructors)

Use `type` to group fields, a constructor, and methods together. Inside a constructor, parameter types are inferred automatically from your fields when you use `set field = param;`!

```era
type Student {
    String name;
    int number;
    String dept;

    // Parameter types (String, int, String) are inferred from the fields above!
    Student using name, number and dept {
        set name = name;
        set number = number;
        set dept = dept;
    }

    function describe returns String {
        return name + " (#" + number + ", " + dept + ")";
    }
}

function main {
    Student s = new Student using "Asha", 101 and "Computer Science";
    print s.describe;      // zero-arg method without ()
    print s.describe();    // identical with ()
}
```

---

## 7. Readable Lists, Maps, Sets & `Collections`

In ERA, you do not need noisy `<...>` angle brackets or empty `()` in everyday code. Use `of` (and `and` for two type parameters) plus `using`!

### Lists

```era
function main {
    List of String names = new List;
    names.add using "Alice";
    names.add using "Bob";
    names.add using "Charlie";

    first = names.get using 0;
    print "First:", first, "Count:", names.size;
    print "Last:", names[2];

    names[1] = "Bhavna";
    print "Updated:", names[1];
}
```

### Polymorphic `Collections` Variables, `Map`, and `Set`

You can store any `List`, `Map`, or `Set` in a `Collections` variable while keeping full compile-time type safety! Note that using `Map`, `Set`, or `Collections.*` automatically resolves the standard `Collections` module.

```era
function main {
    Collections names = new List of String;
    names.add using "Alice";
    names.add using "Bob";
    first = names.get using 0;
    print "Name:", first, "Total:", names.size;

    Collections rollNames = new Map of Integer and String;
    rollNames.put using 101 and "Asha";
    rollNames.put using 102 and "Ravi";
    student101 = rollNames.get using 101;
    print "Roll 101:", student101, "Has 102:", (rollNames.containsKey using 102);

    Collections tags = new Set of String;
    tags.add using "era";
    tags.add using "vm";
    tags.add using "era";    // duplicate ignored
    print "Unique tags:", tags.size;
}
```

> **Alternative syntax:** If you already know Java or TypeScript, `List<String>`, `Map<Integer, String>`, `new List<String>()`, and `names.add("Alice")` are also accepted and compile to the exact same bytecode.

---

## 8. Modules (`use`) & Passing Functions as Callbacks

### Splitting Code Across Files with `use`

Import standard library modules or your own local files with `use`:

```era
use Math
use helpers.student      // resolves helpers/student.era (or helpers/student/student.era)
use "./utils.era"        // explicit relative file path
```

Example using `Math`:

```era
use Math

function main {
    print "Square root of 81:", Math.sqrt(81);
    print "Hypotenuse (3, 4):", Math.hypot(3, 4);
    print "PI:", Math.PI;
}
```

### Passing Named Functions & Lambdas

You can pass a named function directly as a callback (like `filter(isEven)`) or write an inline lambda `(x) => ...`:

```era
use Stream

function isEven using int n returns bool {
    return n % 2 == 0;
}

function doubleIt using int n returns int {
    return n * 2;
}

function main {
    List of int nums = new List;
    nums.add using 1;
    nums.add using 2;
    nums.add using 3;
    nums.add using 4;

    List of int result = Stream.of(nums)
        .filter(isEven)
        .map(doubleIt)
        .toList();

    print "Doubled evens count:", result.size;
    print "Values:", result[0], result[1];
}
```

---

## 9. OOP Phase A & Checking Your Code with `era check`

> **Coming in the next preview release (`preview-0.2`).** Visibility, interfaces, enums, `is`/`as`, custom `toString()`, inheritance (`extends`, `override`, `super`, `abstract`, `final`), `match` expressions, generic `where T is Constraint` bounds, and `era check`/`era watch` are implemented on `preview-0.2`.

### Visibility, Interfaces, Enums, `is`/`as`, and `toString()`

- Mark fields, constructors, and methods `public`, `private`, or `protected` to control who can access them.
- Define a shared contract with `interface` and adopt one or more with `implements`.
- Group named constants with `enum` and inspect `.name`, `.ordinal`, and `.values()`.
- Check types at runtime with `is`, cast safely with `as`, and define `toString()` to customize how `print` and `+` display your type.

```era
enum Priority { Low, Normal, High }

interface Drawable {
    function describe returns String;
}

type Circle implements Drawable {
    private double radius;

    public Circle using double radius {
        set radius = radius;
    }

    public function describe returns String {
        return "circle(r=" + radius + ")";
    }

    public function toString returns String {
        return "Circle[" + radius + "]";
    }
}

function main {
    Circle c = new Circle using 2.0;
    Drawable d = c;
    print d.describe();
    print c;

    if d is Circle {
        Circle unwrapped = d as Circle;
        print unwrapped;
    }

    Priority p = Priority.High;
    print p.name, p.ordinal;
}
```

Run the full showcase example with:

```powershell
.\era.cmd run examples\oop_showcase.era
```

### Checking Code with Guardian (`era check` and `era watch`)

Run static checks without generating bytecode:

```powershell
era check hello.era
era check --strict hello.era
era watch hello.era
```

Guardian v2 warns about `possibly-null`, `possible-division-by-zero`, and `possible-list-out-of-range` (plus unused variables, unreachable code, and infinite loops). To silence an intentional warning — never an error — add a comment on the same line or the line above:

```era
int unused = 1; // guardian: ignore unused-variable example
```

---

## 10. Common Beginner Errors & How to Fix Them

ERA's compiler (`erac`) checks your code before running and gives friendly hints when common mistakes happen:

| Mistake | Compiler Message | Fix |
|---|---|---|
| Writing `class Car { ... }` | `Keyword 'class' is reserved for future use` | Use `type Car { ... }` |
| Writing `string s = "hi";` | `Non-primitive/type name must use 'String' (not 'string')` | Capitalize `String` |
| Writing `boolean ok = true;` | `Non-primitive/type name must use 'bool' (not 'boolean')` | Use `bool` (or `Boolean`) |
| Writing `number x = 5;` | `Type 'number' was removed — use 'int', 'long', 'float', or 'double'` | Pick `int`, `long`, `float`, or `double` |
| Writing `Print "hi";` | `Unknown statement 'Print' — did you mean lowercase 'print'?` | Use lowercase `print` |
| Typo like `Sting s = "hi";` | `Unknown type 'Sting' — did you mean 'String'?` | Fix the spelling |
| Putting `3000000000` in `int` | `Integer literal '3000000000' is out of range for 32-bit int (-2147483648..2147483647); use '3000000000L' for long` | Add `L` suffix and use `long` |
| Assigning `double` to `int` | `Expected a 'int' value, but got 'double'` | Call `.toInt()` explicitly |
| Nesting `using` without `()` | `Use parentheses when nesting a 'using' call` | Write `f using (g using x) and y` or `f(g(x), y)` |
| Writing `loop int i = 0 until n` | `To count with 'until', write 'loop int i from <start> until <end>' or 'loop from int i = <start> until <end>'` | Use `from`: `loop int i from 0 until n` |

---

## Next Steps

- Browse every built-in method and standard library type in [STDLIB_REFERENCE.md](STDLIB_REFERENCE.md).
- Curious what happens under the hood from `.era` text to bytecode and VM execution? Read [ARCHITECTURE_INCH_BY_INCH.md](ARCHITECTURE_INCH_BY_INCH.md).
