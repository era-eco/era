# ERA Standard Library & Built-In Reference (`v0.2.0` + Wave 1 Pure-ERA Additions)

This reference documents every **compiler built-in** (`String`, `List`, primitive conversions), the core **pure-ERA standard library modules** (`System`, `Convert`, `Math`, `Io`, `StringBuilder`, `Scanner`, `File`, `Collections`, `Map`, `Set`, `OrderedMap`, `Counter`, `PriorityQueue`, `Optional`, `Stack`, `Queue`, `Deque`, `StringMap`, `StringSet`, `Random`, `Stream`, `Time`, `DateTime`, `Duration`, `Stopwatch`, `Errors`, `Types`, `Stats`, `Text`, `Paths`, `IterTools`, `TestReport`, `Assertions`, `Graph`, `DiGraph`, `CliParser`, `CliArgs`, `Validate`), and the **EDK `era.data` modules** (`Ini`, `Toml`, `Xml`, plus `Csv` and `Json`).

> **Verification Status:** Built-in compiler methods (`String`, `List`, and `.toInt`/`.toLong`/`.toFloat`/`.toDouble`/`.toString`) are verified directly against Wave 1 `erac`/`era`. Post-Wave-2 integration gate PASSED on `preview-0.2`: `compiler\m1\build.ps1` exit `0`, `tests\m1\run_tests.ps1` `116 passed, 0 failed, 116 total` (including `10` `V02SyntaxAndTypesTests` + `4` `V02StdlibTests`), `ude\tests\run_ude_tests.ps1` `8 passed, 0 failed, 8 total`, `dotnet build Era.sln --configuration Release` `0 Warning(s), 0 Error(s)`, and `scripts\package.ps1` standalone bundle examples exit `0`. Linux CI execution remains unverified locally until pushed to GitHub Actions. Pure-ERA Wave 1 modules added after `v0.2.0` are documented from the current repository source and demonstrated in [examples/wave1_stdlib_showcase.era](../examples/wave1_stdlib_showcase.era).

---

## Quick Module Index

| Module | `use` Import | Types Provided | Backing Syscalls |
|---|---|---|---|
| Compiler Built-ins | *(no `use` needed)* | `int`, `long`, `float`, `double`, `bool`, `String`, `List of T` | Opcodes + syscalls `32..48, 62` |
| System & Convert | `use System` | `System`, `Convert` | `0..5, 43..46, 49, 60..61, 63` |
| Math | `use Math` | `Math` | `17..28, 55..59` + pure ERA helpers |
| I/O & Files | `use Io` | `StringBuilder`, `Io`, `Scanner`, `File` | `6..16, 29..35, 52..54` |
| Collections | `use Collections` *(auto-resolved for `Map`, `Set`, `Collections.*`)* | `Optional of T`, `Stack of T`, `Queue of T`, `Deque of T`, `StringMap of V`, `StringSet`, `Map of K and V`, `Set of T`, `OrderedMap of K and V`, `Counter of T`, `PriorityQueue of T`, `Random`, `Collections` | `28, 47..48` |
| Stream | `use Stream` | `Stream of T` | Pure ERA over `List` / `Optional` |
| Time & DateTime | `use Time` | `Time`, `DateTime`, `Duration`, `Stopwatch` | `49..51, 60..61` + pure ERA |
| Errors | `use Errors` *(auto-resolved for error types / `try`/`catch`/`throw`)* | `Error`, `Exception`, `RuntimeError`, `InvalidArgumentError`, `NullReferenceError`, `IndexOutOfBoundsError`, `ArithmeticError`, `StateError`, `IOError`, `NotFoundError`, `TimeoutError`, `ParseError`, `NebulaError`, `SpaceError` | Pure ERA (OOP inheritance) |
| Types | `use Types` *(auto-resolved for `Number`, `BigInt`, `BigDecimal`, `Fraction`, `Complex`)* | `Number`, `BigInt`, `BigDecimal`, `Fraction`, `Complex` | Pure ERA |
| Stats | `use Stats` | `Stats` | Pure ERA |
| Text | `use Text` | `Text` | Pure ERA |
| Paths | `use Path` *(NOT `use Paths`)* | `Paths` | Pure ERA |
| IterTools | `use IterTools` | `IterTools` | Pure ERA |
| Test | `use Test` | `TestReport`, `Assertions` | Pure ERA |
| Graph | `use Graph` | `Graph`, `DiGraph` | Pure ERA |
| Cli | `use Cli` | `CliArgs`, `CliParser` | Pure ERA over `Collections` |
| Validate | `use Validate` | `Validate` | Pure ERA |
| EDK Data (`era.data`) | `use Ini` / `use era.data.ini`, `use Toml` / `use era.data.toml`, `use Xml` / `use era.data.xml` *(plus `Csv`, `Json`)* | `Ini`, `Toml`, `Xml`, `XmlNode` *(plus `Csv`, `Json`)* | Pure ERA |

**Calling convention reminder:** Every method in ERA supports both parentheses (`s.replace("a", "b")`) and natural-language `using` style (`s.replace using "a" and "b"`). Zero-argument methods may omit `()` (e.g. `s.trim` or `s.trim()`).

---

## 1. Primitive Conversions (Built-In)

Available on `int`, `long`, `float`, `double`, `bool` (`.toString` only), and `String` without any `use` import.

| Member / Method | Receiver | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `.toInt` / `.toInt()` | numeric, `String` | `int` | `(int) x` / `Integer.parseInt(s)` | Numeric: truncates toward zero (emits `CONV` `L2I`/`F2I`/`D2I`). `String`: trims whitespace and parses 64-bit signed integer via `_str_to_i64` then narrows `L2I`; VM traps on invalid text. |
| `.toLong` / `.toLong()` | numeric, `String` | `long` | `(long) x` / `Long.parseLong(s)` | Numeric: widens/truncates to 64-bit signed (`I2L`/`F2L`/`D2L`). `String`: trims and parses signed 64-bit integer; traps on invalid text. |
| `.toFloat` / `.toFloat()` | numeric, `String` | `float` | `(float) x` / `Float.parseFloat(s)` | Numeric: converts to 32-bit IEEE-754 float. `String`: parses invariant float via `_str_to_f64` + `D2F`; traps on invalid text, `NaN`, or `Infinity`. |
| `.toDouble` / `.toDouble()` | numeric, `String` | `double` | `(double) x` / `Double.parseDouble(s)` | Numeric: widens to 64-bit IEEE-754 double. `String`: parses invariant double via `_str_to_f64`; traps on invalid text, `NaN`, or `Infinity`. |
| `.toString` / `.toString()` | numeric, `bool`, `String`, user `type` | `String` | `String.valueOf(x)` / `obj.toString()` | Formats `int`/`long` base-10, `float` round-trip `"R"`, `double` `"G15"` (integer-valued `< 1e15` without `.0`), `bool` as `"true"`/`"false"`. |

```era
int n = 42;
double d = n;            // implicit widening (int -> double)
int whole = 3.9.toInt;   // 3
long big = "9000".toLong;
String txt = n.toString; // "42"
```

---

## 2. `String` (Built-In Immutable UTF-8 Text)

`String` values are heap-allocated immutable UTF-8 objects (`EraStringObj`). `==` and `!=` compare `String` contents by ordinal value (like Java `.equals`), and `+` performs string concatenation when either operand is a `String`.

| Member / Method | Signature | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `.length` / `.size` | *(zero-arg property)* | `int` | `s.getBytes(UTF_8).length` | Returns UTF-8 **byte** length (`STRLEN` + `D2I`). |
| `.isEmpty` / `.isEmpty()` | *(zero-arg)* | `bool` | `s.isEmpty()` | `true` when UTF-8 length is `0`. |
| `.toUpperCase` / `.toUpperCase()` | *(zero-arg)* | `String` | `s.toUpperCase(Locale.ROOT)` | Invariant uppercase copy (`_str_upper`). |
| `.toLowerCase` / `.toLowerCase()` | *(zero-arg)* | `String` | `s.toLowerCase(Locale.ROOT)` | Invariant lowercase copy (`_str_lower`). |
| `.trim` / `.trim()` | *(zero-arg)* | `String` | `s.trim()` | Removes leading and trailing whitespace (`_str_trim`). |
| `.hashCode` / `.hashCode()` | *(zero-arg)* | `int` | `s.hashCode()` | Deterministic 32-bit string hash (`_str_hash_code`). |
| `.byteAt(int idx)` | `(int) -> int` | `int` | `s.getBytes(UTF_8)[idx] & 0xFF` | Returns byte `0..255` at UTF-8 byte offset `idx`; traps if out of bounds. |
| `.charAt(int idx)` | `(int) -> String` | `String` | `String.valueOf(s.charAt(idx))` | Returns 1-byte slice at `idx` (`STRSLICE(s, idx, 1)`); traps if out of bounds. |
| `s[int idx]` | `(int) -> String` | `String` | — | Equivalent to `s.slice(idx, 1)`. |
| `.slice(int start, int len)` | `(int, int) -> String` | `String` | — | UTF-8 byte slice of length `len` starting at `start`; traps if out of range. |
| `.substring(int start)` | `(int) -> String` | `String` | `s.substring(start)` | Slice from `start` to `s.length`. |
| `.substring(int start, int end)` | `(int, int) -> String` | `String` | `s.substring(start, end)` | Slice from `start` (inclusive) to `end` (exclusive). |
| `.indexOf(String needle)` | `(String) -> int` | `int` | `s.indexOf(needle)` | Ordinal first index of `needle`, or `-1` if absent. |
| `.lastIndexOf(String needle)` | `(String) -> int` | `int` | `s.lastIndexOf(needle)` | Ordinal last index of `needle`, or `-1` if absent. |
| `.contains(String needle)` | `(String) -> bool` | `bool` | `s.contains(needle)` | `true` if `s.indexOf(needle) >= 0`. |
| `.startsWith(String prefix)` | `(String) -> bool` | `bool` | `s.startsWith(prefix)` | `true` if `s.indexOf(prefix) == 0`. |
| `.endsWith(String suffix)` | `(String) -> bool` | `bool` | `s.endsWith(suffix)` | Checks `s.length >= suffix.length` and trailing slice equality. |
| `.replace(String old, String new)` | `(String, String) -> String` | `String` | `s.replace(old, new)` | Replaces all literal occurrences of `old` with `new` (`old == ""` returns `s`). |
| `.split(String sep)` | `(String) -> List of String` | `List of String` | `s.split(Pattern.quote(sep), -1)` | Splits on literal `sep`; if `sep == ""`, returns 1-char strings. |
| `.equals(String other)` | `(String) -> bool` | `bool` | `s.equals(other)` | Same as `s == other` (ordinal equality). |

```era
String raw = "  alpha,beta,gamma  ";
String clean = raw.trim;
List of String parts = clean.split using ",";
String updated = clean.replace using "beta" and "BETA";
print parts.size, parts[1], updated.contains("BETA");
```

---

## 3. `List of T` / `List<T>` (Built-In Dynamic Array)

Lists are typed, growable, heap-allocated arrays (`EraListObj`). Create with `List of T xs = new List;` or `new List of T`.

| Member / Method | Signature | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `.length` / `.size` | *(zero-arg property)* | `int` | `list.size()` | Element count (`LISTLEN` + `D2I`). |
| `.isEmpty` / `.isEmpty()` | *(zero-arg)* | `bool` | `list.isEmpty()` | `true` when `size == 0`. |
| `.add(T item)` | `(T) -> void` | `void` | `list.add(item)` | Appends `item` to end of list (`LISTADD`). |
| `.get(int index)` / `list[index]` | `(int) -> T` | `T` | `list.get(index)` | Returns element at `0 <= index < size`; traps if out of bounds. |
| `.set(int index, T value)` / `list[index] = value` | `(int, T) -> void` | `void` | `list.set(index, value)` | Overwrites element at `index`; traps if out of bounds. |
| `.insert(int index, T value)` | `(int, T) -> void` | `void` | `list.add(index, value)` | Shifts elements right from `index` and inserts `value`. |
| `.removeAt(int index)` | `(int) -> void` | `void` | `list.remove(index)` | Removes element at `index` (`_list_remove_at`); traps if out of bounds. |
| `.clear` / `.clear()` | *(zero-arg)* | `void` | `list.clear()` | Empties list in place (`_list_clear`). |
| `.indexOf(T item)` | `(T) -> int` | `int` | `list.indexOf(item)` | First index where element `== item`, or `-1`. |
| `.contains(T item)` | `(T) -> bool` | `bool` | `list.contains(item)` | `true` if `indexOf(item) >= 0`. |

```era
List of String names = new List;
names.add using "Alice";
names.add using "Bob";
names.insert using 1 and "Asha";
first = names.get using 0;
print first, names[1], names.size, (names.contains using "Bob");
```

---

## 4. `System` & `Convert` (`use System`)

Source: `stdlib/system/system.era`

### `System` (Static Utility Type)

| Method | Parameters | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `System.exit` | `int code` | `void` | `System.exit(code)` | Terminates VM via `_sys_exit` (`VmExitException(code)`). |
| `System.currentTimeMillis` | — | `long` | `System.currentTimeMillis()` | UTC milliseconds since 1970-01-01 (`_sys_now_millis_i64`). |
| `System.nanoTime` | — | `long` | `System.nanoTime()` | High-resolution monotonic nanoseconds (`_sys_now_nanos_i64`). |
| `System.sleepMillis` | `long ms` | `void` | `Thread.sleep(ms)` | Sleeps `ms` milliseconds (`_sys_sleep_ms`); traps if `ms < 0L`. |
| `System.getenv` | `String name` | `String` | `System.getenv(name)` | Returns env variable value or `null` if unset (`_sys_getenv`). |
| `System.argCount` | — | `int` | `args.length` | Program CLI argument count (`_sys_arg_count`). |
| `System.arg` | `int index` | `String` | `args[index]` | Program CLI argument at `index`; traps if out of bounds. |
| `System.lineSeparator` | — | `String` | `System.lineSeparator()` | Returns `"\n"`. |

### `Convert` (Static Parsing & Formatting Helpers)

| Method | Parameters | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `Convert.parseInt` | `String s` | `int` | `Integer.parseInt(s)` | Parses `s` to 32-bit `int`; VM traps on invalid syntax. |
| `Convert.parseLong` | `String s` | `long` | `Long.parseLong(s)` | Parses `s` to 64-bit `long`; VM traps on invalid syntax. |
| `Convert.parseDouble` | `String s` | `double` | `Double.parseDouble(s)` | Parses `s` to `double`; VM traps on invalid syntax, `NaN`, or `Infinity`. |
| `Convert.isInt` / `isLong` | `String s` | `bool` | — | Safe checks (`_str_is_i64` + 32-bit range for `isInt`); return `false` on `null` or non-integer text. |
| `Convert.isDouble` | `String s` | `bool` | — | Safe check (`_str_is_f64`); returns `false` on `null`, `NaN`, `Infinity`, or bad text. |
| `Convert.tryParseInt` / `tryParseLong` / `tryParseDouble` | `String s, fallback` | `int` / `long` / `double` | — | Safe parse returning `fallback` when parsing check fails. |
| `Convert.toHexString` | `long n` | `String` | `Long.toHexString(n)` | Lowercase hexadecimal string via `_str_to_hex`. |

```era
use System

function main {
    long t0 = System.nanoTime();
    if Convert.isInt using "255" {
        int val = Convert.parseInt using "255";
        print "Hex:", (Convert.toHexString using val);
    }
    System.sleepMillis using 10L;
    long elapsed = System.nanoTime() - t0;
    print "Elapsed ns:", elapsed;
}
```

---

## 5. `Math` (`use Math`)

Source: `stdlib/math/math.era`

### Constants

- `Math.PI` (`double`) = `3.141592653589793`
- `Math.E` (`double`) = `2.718281828459045`

### Methods

| Category | Method | Parameters | Return Type | Java Equivalent | Notes |
|---|---|---|---|---|---|
| Bounds & Sign | `Math.min` | `double a, double b` | `double` | `Math.min(a, b)` | Returns smaller value (`int`/`long`/`float` widen to `double`). |
| | `Math.max` | `double a, double b` | `double` | `Math.max(a, b)` | Returns larger value. |
| | `Math.abs` | `double x` | `double` | `Math.abs(x)` | Absolute value. |
| | `Math.sign` | `double x` | `double` | `Math.signum(x)` | Returns `1`, `-1`, or `0`. |
| | `Math.clamp` | `double x, double lo, double hi` | `double` | `Math.clamp(x, lo, hi)` | Clamps `x` to `[lo, hi]`. |
| Integer Helpers | `Math.isEven` | `int n` *(or `long`/`double`)* | `bool` | `n % 2 == 0` | Parity check. |
| | `Math.isOdd` | `int n` *(or `long`/`double`)* | `bool` | `n % 2 != 0` | Odd check. |
| | `Math.gcd` | `int a, int b` *(or `long`)* | `int` / `long` | — | Euclidean GCD. |
| | `Math.lcm` | `int a, int b` *(or `long`)* | `int` / `long` | — | Least common multiple; `0` if either input is `0`. |
| | `Math.factorial` | `int n` | `long` | — | Iterative factorial. |
| Powers & Roots | `Math.sqrt` | `double x` | `double` | `Math.sqrt(x)` | Square root (`_math_sqrt`). |
| | `Math.cbrt` | `double x` | `double` | `Math.cbrt(x)` | Cube root (`_math_cbrt`), handles negative inputs. |
| | `Math.pow` | `double b, double e` | `double` | `Math.pow(b, e)` | Exponentiation (`_math_pow`). |
| | `Math.hypot` | `double x, double y` | `double` | `Math.hypot(x, y)` | Overflow-safe `sqrt(x^2 + y^2)` (`_math_hypot`). |
| | `Math.exp` | `double x` | `double` | `Math.exp(x)` | `e^x` (`_math_exp`). |
| | `Math.log` | `double x` | `double` | `Math.log(x)` | Natural logarithm (`_math_log`). |
| | `Math.log10` | `double x` | `double` | `Math.log10(x)` | Base-10 logarithm. |
| | `Math.log2` | `double x` | `double` | `Math.log(x) / Math.log(2)` | Base-2 logarithm. |
| Trigonometry | `Math.sin` / `cos` / `tan` | `double rad` | `double` | `Math.sin`/`cos`/`tan` | Radians (`_math_sin`/`cos`/`tan`). |
| | `Math.asin` / `acos` / `atan` | `double x` | `double` | `Math.asin`/`acos`/`atan` | Inverse trig (`_math_asin`/`acos`/`atan`). |
| | `Math.atan2` | `double y, double x` | `double` | `Math.atan2(y, x)` | 2-argument arctangent (`_math_atan2`). |
| | `Math.toRadians` / `toDegrees` | `double angle` | `double` | `Math.toRadians`/`toDegrees` | Angle unit conversion. |
| Rounding & RNG | `Math.floor` / `ceil` / `round` | `double x` | `double` | `Math.floor`/`ceil`/`round` | `round` uses midpoint away-from-zero (`_math_round`). |
| | `Math.random` | — | `double` | `Math.random()` | Uniform `[0.0, 1.0)` (`_math_random`). |
| Wave 1 Additions | `Math.comb` | `int n, int k` | `long` | — | Binomial coefficient; returns `0L` if `k > n`, throws `InvalidArgumentError` if `n < 0` or `k < 0`. |
| | `Math.perm` | `int n, int k` | `long` | — | Permutations; returns `0L` if `k > n`, throws `InvalidArgumentError` if `n < 0` or `k < 0`. |
| | `Math.isqrt` | `long n` | `long` | — | Exact integer square root; throws `InvalidArgumentError` if `n < 0L`. |
| | `Math.isPrime` | `long n` | `bool` | — | Deterministic 6k±1 trial division up to `Math.isqrt(n)`. |
| | `Math.expm1` | `double x` | `double` | `Math.expm1(x)` | Accurate `e^x - 1` (16-term Taylor series for `|x| < 0.1`). |
| | `Math.log1p` | `double x` | `double` | `Math.log1p(x)` | Accurate `ln(1 + x)` (20-term Taylor series for `|x| < 0.1`). |
| | `Math.lerp` | `double a, double b, double t` | `double` | — | Linear interpolation `a + (b - a) * t`. |
| | `Math.clampInt` | `int value, int minVal, int maxVal` | `int` | `Math.clamp(v, lo, hi)` | Clamps `int` to `[minVal, maxVal]`; throws `InvalidArgumentError` if `minVal > maxVal`. |
| | `Math.clampDouble` | `double value, double minVal, double maxVal` | `double` | `Math.clamp(v, lo, hi)` | Clamps `double` to `[minVal, maxVal]`; throws `InvalidArgumentError` if `minVal > maxVal`. |
| | `Math.sinh` / `cosh` / `tanh` | `double x` | `double` | `Math.sinh`/`cosh`/`tanh` | Pure-ERA hyperbolic trig (`sinh`/`tanh` use `expm1` near `0`; `tanh` saturates to `±1.0` for `|x| > 20.0`). |

---

## 6. `Io`, `StringBuilder`, `Scanner`, & `File` (`use Io`)

Source: `stdlib/io/io.era`

### `StringBuilder` (Instance Type)

| Method | Parameters | Return Type | Java Equivalent | Behavior |
|---|---|---|---|---|
| `new StringBuilder` | — | `StringBuilder` | `new StringBuilder()` | Creates empty buffer. |
| `.append` | `String text` | `StringBuilder` | `sb.append(text)` | Appends `"null"` if `text == null`. Returns `this` for chaining. |
| `.appendInt` | `int value` | `StringBuilder` | `sb.append(int)` | Formats 32-bit int (`_str_from_int`). |
| `.appendLong` | `long value` | `StringBuilder` | `sb.append(long)` | Formats 64-bit long (`_str_from_long`). |
| `.appendFloat` | `float value` | `StringBuilder` | `sb.append(float)` | Formats 32-bit float (`_str_from_float`). |
| `.appendDouble` / `.appendNumber` | `double value` | `StringBuilder` | `sb.append(double)` | Formats 64-bit double (`_str_from_number`). |
| `.appendBool` | `bool value` | `StringBuilder` | `sb.append(boolean)` | Appends `"true"` or `"false"`. |
| `.appendByte` | `int b` | `StringBuilder` | `sb.append((char) b)` | Appends single byte (`0..255`, traps out of range). |
| `.appendLine` | `String text` | `StringBuilder` | `sb.append(text).append('\n')` | Appends `text` plus `"\n"`. |
| `.length` / `.count` | — | `int` | `sb.length()` / segment count | Buffer length / part count. |
| `.clear` | — | `void` | `sb.setLength(0)` | Resets buffer. |
| `.toString` | — | `String` | `sb.toString()` | Joins all parts into one `String` (`_str_join`). |

### `Io` (Console I/O Static Helpers)

| Method | Parameters | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `Io.print` | `String text` | `void` | `System.out.print(text)` | Writes without trailing newline (`_io_print`). |
| `Io.println` | `String text` | `void` | `System.out.println(text)` | Writes with trailing `"\n"`. |
| `Io.printInt` | `int value` | `void` | `System.out.print(int)` | Prints formatted `int` without newline. |
| `Io.printNumber` | `double value` | `void` | `System.out.print(double)` | Prints formatted `double` without newline. |
| `Io.readLine` | — | `String` | `BufferedReader.readLine()` | Reads stdin line; returns `null` at EOF. |
| `Io.readByte` | — | `int` | `System.in.read()` | Reads next character/byte or `-1` at EOF. |
| `Io.writeByte` | `int b` | `void` | `System.out.write(b)` | Writes raw byte to stdout. |
| `Io.readInt` | — | `int` | `Scanner.nextInt()` | Skips whitespace, parses signed decimal int from stdin; exits `2` if no digits. |
| `Io.isSpace` | `int ch` | `bool` | `Character.isWhitespace(ch)` | Checks ASCII space, tab, LF, CR (`32, 9, 10, 13`). |

### `Scanner` (Tokenized Text & Stdin Reader)

| Constructor / Method | Parameters | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `new Scanner` | — | `Scanner` | `new Scanner(System.in)` | Reads tokens/lines from stdin. |
| `Scanner.fromText` | `String text` | `Scanner` | `new Scanner(text)` | Reads tokens/lines from an in-memory `String`. |
| `.hasNext` | — | `bool` | `sc.hasNext()` | `true` if another non-whitespace token exists. |
| `.next` | — | `String` | `sc.next()` | Next whitespace-delimited token. |
| `.nextLine` | — | `String` | `sc.nextLine()` | Next line (or remainder of current line). |
| `.nextInt` | — | `int` | `sc.nextInt()` | Parses next token as `int`. |
| `.nextLong` | — | `long` | `sc.nextLong()` | Parses next token as `long`. |
| `.nextDouble` | — | `double` | `sc.nextDouble()` | Parses next token as `double`. |
| `.close` | — | `void` | `sc.close()` | Marks scanner closed. |

### `File` (Filesystem Static Helpers)

| Method | Parameters | Return Type | Java Equivalent | Behavior & Edge Cases |
|---|---|---|---|---|
| `File.exists` | `String path` | `bool` | `Files.exists(p)` | Checks file existence (`_file_exists`). |
| `File.isDirectory` | `String path` | `bool` | `Files.isDirectory(p)` | Checks directory existence (`_file_is_dir`). |
| `File.readText` | `String path` | `String` | `Files.readString(p)` | Reads UTF-8 file text; traps on I/O error. |
| `File.writeText` | `String path, String content` | `void` | `Files.writeString(p, s)` | Creates/overwrites UTF-8 file (no BOM). |
| `File.appendText` | `String path, String content` | `void` | `Files.writeString(..., APPEND)` | Appends UTF-8 text. |
| `File.readLines` | `String path` | `List of String` | `Files.readAllLines(p)` | Splits lines handling `\n` and `\r\n`. |
| `File.writeLines` | `String path, List of String lines` | `void` | `Files.write(p, lines)` | Writes lines joined by `"\n"`. |
| `File.readBytes` | `String path` | `List of double` | `Files.readAllBytes(p)` | Wraps `_file_read_bytes` (`List of double` byte values `0..255`). |
| `File.writeBytes` | `String path, List of double bytes` | `void` | `Files.write(p, bytes)` | Validates each byte `0..255` and writes binary file. |
| `File.delete` | `String path` | `bool` | `Files.deleteIfExists(p)` | Deletes file if present; returns `true` if deleted. |
| `File.listDir` | `String path` | `List of String` | `Files.list(p)` | Sorted file/dir entry names (`_file_list_dir`). |
| `File.makeDirs` | `String path` | `void` | `Files.createDirectories(p)` | Creates directories recursively (`_file_make_dirs`). |

```era
use Io

function main {
    Scanner sc = Scanner.fromText using "Asha 95 3.85";
    String name = sc.next();
    int score = sc.nextInt();
    double gpa = sc.nextDouble();
    print name, score, gpa;
}
```

---

## 7. `Collections`, `Map`, `Set`, `OrderedMap`, `Counter`, `PriorityQueue`, `Optional`, `Stack`, `Queue`, `Deque`, `Random` (`use Collections`)

Source: `stdlib/collections/collections.era`

> **Auto-import & Polymorphic `Collections`:** Using `Map`, `Set`, or `Collections.*` automatically resolves `stdlib/collections/collections.era` in `ModuleLoader`. Declaring `Collections x = new List of String;` or `Collections m = new Map of Integer and String;` preserves the concrete backing type (`List<String>`, `Map<int, String>`, `Set<T>`) for static type checking!

### `Map of K and V` (`Map<K, V>`) and `StringMap of V`

| Method | Parameters | Return Type | Java Equivalent | Notes |
|---|---|---|---|---|
| `new Map of K and V` | — | `Map of K and V` | `new HashMap<K, V>()` | Converts key `K` to string key (`key + ""`); works with `Integer`, `Long`, `String`, etc. |
| `.put` | `K key, V value` | `void` | `map.put(k, v)` | Inserts or updates value for `key`. |
| `.get` | `K key` | `V` | `map.get(k)` | Returns stored value (traps if missing; use `containsKey` or `getOrDefault`). |
| `.getOrDefault` | `K key, V fallback` | `V` | `map.getOrDefault(k, def)` | Returns `fallback` if `key` is absent. |
| `.containsKey` | `K key` | `bool` | `map.containsKey(k)` | Membership test. |
| `.remove` | `K key` | `bool` | `map.remove(k) != null` | Removes key if present. |
| `.keys` | — | `List of String` | `new ArrayList<>(map.keySet())` | Returns keys list (on `StringMap`, `.keys()`). |
| `.size` / `.isEmpty` / `.clear` | — | `int` / `bool` / `void` | `size()` / `isEmpty()` / `clear()` | Standard collection size/empty/clear. |

### `Set of T` (`Set<T>`) and `StringSet`

| Method | Parameters | Return Type | Java Equivalent | Notes |
|---|---|---|---|---|
| `new Set of T` | — | `Set of T` | `new HashSet<T>()` | Deduplicated collection. |
| `.add` | `T item` | `bool` / `void` | `set.add(item)` | Ignores duplicates. |
| `.contains` | `T item` | `bool` | `set.contains(item)` | Membership check. |
| `.remove` | `T item` | `bool` | `set.remove(item)` | Removes `item` if present. |
| `.toList` | — | `List of T` | `new ArrayList<>(set)` | Snapshot as `List of T`. |
| `.size` / `.isEmpty` / `.clear` | — | `int` / `bool` / `void` | `size()` / `isEmpty()` / `clear()` | Standard queries/clear. |

### `Optional of T`, `Stack of T`, `Queue of T`, `Deque of T`, `Random`

- **`Optional of T`:** `Optional.of(T)`, `Optional.empty()`, `.isPresent() -> bool`, `.get() -> T` (traps if empty), `.orElse(T fallback) -> T`.
- **`Stack of T` (LIFO):** `.push(T)`, `.pop() -> T` (traps if empty), `.peek() -> T`, `.size() -> int`, `.isEmpty() -> bool`.
- **`Queue of T` (FIFO):** `.enqueue(T)`, `.dequeue() -> T` (traps if empty), `.peek() -> T`, `.size() -> int`, `.isEmpty() -> bool`.
- **`Deque of T` (Double-ended queue):** `.addFirst(T)`, `.addLast(T)`, `.removeFirst() -> T`, `.removeLast() -> T`, `.peekFirst() -> T`, `.peekLast() -> T`, `.size() -> int`, `.isEmpty() -> bool`.
- **`Random`:** `new Random()` or `Random.withSeed(long seed)`, `.nextInt() -> int`, `.nextIntBound(int bound) -> int`, `.nextLong() -> long`, `.nextDouble() -> double`, `.nextBool() -> bool`.

### `Collections` Static Algorithms

| Method | Parameters | Return Type | Java Equivalent |
|---|---|---|---|
| `Collections.sort` / `sortInts` / `sortLongs` | `List of double` / `int` / `long` | `void` | `Collections.sort(list)` |
| `Collections.sortStrings` | `List of String` | `void` | `Collections.sort(strings)` |
| `Collections.sortWith` | `List of T, (T, T) -> double cmp` | `void` | `Collections.sort(list, cmp)` |
| `Collections.binarySearch` / `binarySearchInt` / `binarySearchString` | `List of double/int/String, val` | `int` | `Collections.binarySearch(list, val)` |
| `Collections.reverse` | `List of T` | `void` | `Collections.reverse(list)` |
| `Collections.shuffle` | `List of T` | `void` | `Collections.shuffle(list)` |
| `Collections.copy` | `List of T` | `List of T` | `new ArrayList<>(list)` |
| `Collections.fill` | `List of T, T value` | `void` | `Collections.fill(list, value)` |
| `Collections.indexOf` / `lastIndexOf` / `contains` | `List of T, T item` | `int` / `int` / `bool` | `list.indexOf` / `lastIndexOf` / `contains` |
| `Collections.frequency` | `List of T, T item` | `int` | `Collections.frequency(list, item)` |
| `Collections.sum` / `sumInts` / `sumLongs` | `List of double` / `int` / `long` | `double` / `int` / `long` | Numeric summation |
| `Collections.min` / `max` / `minInt` / `maxInt` | `List of double` / `int` | `double` / `int` | Numeric min/max (empty list traps) |

### `OrderedMap<K, V>` (Insertion-Order Map)

Keys are indexed by `key + ""` in an internal `StringMap<int>` while maintaining parallel key and value lists to preserve insertion order.

| Constructor / Method | Exact Signature | Return Type | Notes |
|---|---|---|---|
| `new OrderedMap<K, V>()` | `OrderedMap` | `OrderedMap<K, V>` | Creates an empty insertion-order map. |
| `.put` | `put using K key and V value returns void` | `void` | Inserts a new entry at the end or updates value in place (order unchanged). |
| `.get` | `get using K key returns V` | `V` | Returns stored value; traps if `key` is missing (use `containsKey` or `getOrDefault`). |
| `.getOrDefault` | `getOrDefault using K key and V fallback returns V` | `V` | Returns `fallback` when `key` is absent. |
| `.containsKey` | `containsKey using K key returns bool` | `bool` | Membership test. |
| `.remove` | `remove using K key returns bool` | `bool` | Removes entry and shifts/re-indexes subsequent entries to preserve insertion order; returns `false` if absent. |
| `.keys` | `keys returns List of K` | `List of K` | Copy of keys in insertion order. |
| `.values` | `values returns List of V` | `List of V` | Copy of values in insertion order. |
| `.size` | `size returns int` | `int` | Number of entries. |
| `.isEmpty` | `isEmpty returns bool` | `bool` | `true` when size is `0`. |
| `.clear` | `clear returns void` | `void` | Removes all entries. |

### `Counter<T>` (Frequency Counter)

Tracks integer counts per key in a backing `Map<T, int>` along with the running sum of increments.

| Constructor / Method | Exact Signature | Return Type | Notes |
|---|---|---|---|
| `new Counter<T>()` | `Counter` | `Counter<T>` | Creates an empty counter. |
| `.increment` | `increment using T item returns void` | `void` | Calls `incrementBy(item, 1)`. |
| `.incrementBy` | `incrementBy using T item and int delta returns void` | `void` | Adds `delta` to `item`'s count and `total`. |
| `.count` | `count using T item returns int` | `int` | Current count for `item` (`0` if absent). |
| `.contains` | `contains using T item returns bool` | `bool` | `true` if `item` has been recorded. |
| `.total` | `total returns int` | `int` | Sum of all deltas recorded since construction or last `clear`. |
| `.keys` | `keys returns List of T` | `List of T` | Copy of distinct recorded keys. |
| `.mostCommon` | `mostCommon using int k returns List of T` | `List of T` | Up to `k` keys sorted by descending count (empty list if `k <= 0` or counter is empty). |
| `.size` | `size returns int` | `int` | Number of distinct keys. |
| `.clear` | `clear returns void` | `void` | Clears all counts and resets `total` to `0`. |

### `PriorityQueue<T>` (Binary Heap Priority Queue)

Stores `(value, int priority)` pairs in a binary heap configurable as a min-heap (`true`) or max-heap (`false`).

| Constructor / Factory / Method | Exact Signature | Return Type | Notes |
|---|---|---|---|
| `new PriorityQueue<T>(minHeap)` | `PriorityQueue using bool minHeap` | `PriorityQueue<T>` | `true` for min-heap (smallest priority first), `false` for max-heap (largest priority first). |
| `PriorityQueue.minQueue` | `static function minQueue<E> returns PriorityQueue<E>` | `PriorityQueue<E>` | Creates a min-heap (`new PriorityQueue<E>(true)`). |
| `PriorityQueue.maxQueue` | `static function maxQueue<E> returns PriorityQueue<E>` | `PriorityQueue<E>` | Creates a max-heap (`new PriorityQueue<E>(false)`). |
| `.push` | `push using T value and int priority returns void` | `void` | Inserts `value` with integer `priority` and sifts up. |
| `.pop` | `pop returns T throws StateError` | `T` | Removes and returns highest-priority value; throws `StateError("PriorityQueue is empty")` if empty. |
| `.peek` | `peek returns T throws StateError` | `T` | Returns highest-priority value without removing; throws `StateError("PriorityQueue is empty")` if empty. |
| `.peekPriority` | `peekPriority returns int throws StateError` | `int` | Returns priority of top element without removing; throws `StateError("PriorityQueue is empty")` if empty. |
| `.size` | `size returns int` | `int` | Number of queued entries. |
| `.isEmpty` | `isEmpty returns bool` | `bool` | `true` when empty. |
| `.clear` | `clear returns void` | `void` | Removes all entries. |

---

## 8. `Stream of T` (`use Stream`)

Source: `stdlib/stream/stream.era` (depends on `use Collections`)

| Method | Parameters | Return Type | Java Equivalent |
|---|---|---|---|
| `Stream.of` | `List of T source` | `Stream of T` | `source.stream()` |
| `Stream.empty` | — | `Stream of T` | `Stream.empty()` |
| `Stream.range` | `int start, int endExclusive` | `Stream of int` | `IntStream.range(start, endExclusive)` |
| `Stream.rangeClosed` | `int start, int endInclusive` | `Stream of int` | `IntStream.rangeClosed(start, endInclusive)` |
| `.filter` | `(T) -> bool pred` | `Stream of T` | `.filter(pred)` |
| `.map` | `(T) -> R mapper` | `Stream of R` | `.map(mapper)` |
| `.flatMap` | `(T) -> Stream of R mapper` | `Stream of R` | `.flatMap(mapper)` |
| `.sorted` | `(T, T) -> double cmp` | `Stream of T` | `.sorted(cmp)` |
| `.distinct` | — | `Stream of T` | `.distinct()` |
| `.take` / `.skip` | `int n` | `Stream of T` | `.limit(n)` / `.skip(n)` |
| `.peek` | `(T) -> void action` | `Stream of T` | `.peek(action)` |
| `.forEach` | `(T) -> void action` | `void` | `.forEach(action)` |
| `.reduce` | `R identity, (R, T) -> R acc` | `R` | `.reduce(identity, acc)` |
| `.count` | — | `int` | `(int) .count()` |
| `.anyMatch` / `allMatch` / `noneMatch` | `(T) -> bool pred` | `bool` | `.anyMatch` / `allMatch` / `noneMatch` |
| `.findFirst` | — | `Optional of T` | `.findFirst()` |
| `.toList` | — | `List of T` | `.toList()` |
| `.joining` | `String sep` | `String` | `Collectors.joining(sep)` |

---

## 9. `Time` & `DateTime` (`use Time`)

Source: `stdlib/time/time.era`

### `Time` (Static Clock & Formatting)

| Method | Parameters | Return Type | Java Equivalent | Backing Syscall |
|---|---|---|---|---|
| `Time.nowMillis` | — | `long` | `System.currentTimeMillis()` | `_sys_now_millis_i64` (60) |
| `Time.nowNanos` | — | `long` | `System.nanoTime()` | `_sys_now_nanos_i64` (61) |
| `Time.sleep` | `long ms` | `void` | `Thread.sleep(ms)` | `_sys_sleep_ms` (49) |
| `Time.formatIso` | `long utcMillis` | `String` | `Instant.ofEpochMilli(ms).toString()` | `_time_format_iso` (50) — UTC `yyyy-MM-ddTHH:mm:ss.fffZ` |

### `DateTime` (UTC Calendar Breakdown)

Construct via `DateTime.fromMillis(long utcMillis)` or `DateTime.now()` (backed by `_time_utc_part` syscall `51`):
- `.toMillis() -> long`
- `.year() -> int`, `.month() -> int` (`1..12`), `.day() -> int` (`1..31`)
- `.hour() -> int` (`0..23`), `.minute() -> int` (`0..59`), `.second() -> int` (`0..59`), `.millisecond() -> int` (`0..999`)
- `.dayOfWeek() -> int`, `.dayOfYear() -> int`
- `.toIsoString() -> String`, `.toString() -> String`

### `Duration` (Millisecond Time Span)

Construct via `new Duration(long milliseconds)` or static factories `Duration.ofMillis(long)`, `Duration.ofSeconds(long)`, `Duration.ofMinutes(long)`, `Duration.ofHours(long)`:
- `.toMillis() -> long`, `.toSeconds() -> double`
- `.plus(Duration other) -> Duration`, `.minus(Duration other) -> Duration` *(throw `NullReferenceError` on `null`)*
- `.isNegative() -> bool`, `.isZero() -> bool`
- `.compareTo(Duration other) -> int` *(throws `NullReferenceError` on `null`)*
- `.toString() -> String` *(formats as `"<ms>ms"`)*

### `Stopwatch` (Elapsed Wall-Clock Timer)

Construct via `new Stopwatch()`:
- `.start() -> void`, `.stop() -> void`, `.reset() -> void`
- `.elapsedMillis() -> long`, `.isRunning() -> bool`

---

## 10. `Errors` — OOP Error Hierarchy (`use Errors`)

Source: `stdlib/errors/errors.era` (also `edk/modules/era.base/errors.era`; auto-imported when error type names or `try`/`catch`/`throw`/`throws`/`fail` appear).

Base type `Error` exposes fields `String message`, `String kind`, `String stackTrace`, constructor `Error using String message`, and methods `.getMessage() -> String`, `.getKind() -> String`, `.getStackTrace() -> String`, and `.toString() -> String` (`kind + ": " + message`, or `kind` when `message` is empty/null).

Every built-in error subtype inherits via `extends` and delegates to `super using message`:

- `Error`
  - `Exception extends Error`
    - `RuntimeError extends Exception`
      - `InvalidArgumentError extends RuntimeError`
      - `NullReferenceError extends RuntimeError`
      - `IndexOutOfBoundsError extends RuntimeError`
      - `ArithmeticError extends RuntimeError`
      - `StateError extends RuntimeError`
    - `IOError extends Exception`
    - `NotFoundError extends Exception`
    - `TimeoutError extends Exception`
    - `ParseError extends Exception`
    - `NebulaError extends Exception`
    - `SpaceError extends Exception`

---

## 11. `Types` — `Fraction`, `Complex` & Extended Numeric Types (`use Types`)

Source: `stdlib/types/types.era` (auto-imported when referencing `Number`, `BigInt`, `BigDecimal`, `Fraction`, or `Complex`).

### `Fraction` (Exact Rational Number)

Construct via `new Fraction(long numerator, long denominator)`. Values are always normalized to lowest terms with a positive denominator; zero denominator throws `ArithmeticError`.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `Fraction.gcdLong` | `long a, long b` | `long` | Non-negative GCD helper (returns `1L` if both are `0L`). |
| `.getNumerator` / `.getDenominator` | — | `long` | Reduced numerator / positive denominator. |
| `.add` / `.subtract` | `Fraction other` | `Fraction` | Throws `NullReferenceError` on `null`. |
| `.multiply` / `.divide` | `Fraction other` | `Fraction` | Throws `NullReferenceError` on `null`; `divide` throws `ArithmeticError` on zero. |
| `.negate` / `.abs` | — | `Fraction` | Returns negated or non-negative `Fraction`. |
| `.toDouble` | — | `double` | Floating-point approximation. |
| `.equals` | `Fraction other` | `bool` | Returns `false` for `null`. |
| `.compareTo` | `Fraction other` | `int` | `-1`, `0`, or `1`; throws `NullReferenceError` on `null`. |
| `.toString` | — | `String` | `"n"` when denominator is `1L`, otherwise `"n/d"`. |

### `Complex` (Double-Precision Complex Number)

Construct via `new Complex(double realPart, double imagPart)`.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `.getReal` / `.getImag` | — | `double` | Real and imaginary components. |
| `.add` / `.subtract` / `.multiply` | `Complex other` | `Complex` | Throws `NullReferenceError` on `null`. |
| `.divide` | `Complex other` | `Complex` | Throws `NullReferenceError` on `null`; throws `ArithmeticError` when divisor is `0 + 0i`. |
| `.conjugate` | — | `Complex` | `(real, -imag)`. |
| `.magnitudeSquared` / `.magnitude` | — | `double` | `real^2 + imag^2` and `sqrt(real^2 + imag^2)`. |
| `.toString` | — | `String` | Formats as `"a"`, `"a + bi"`, or `"a - bi"`. |

*(Also in `stdlib/types/types.era`: `Number`, `BigInt`, and `BigDecimal`.)*

---

## 12. `Stats` (`use Stats`)

Source: `stdlib/stats/stats.era` — Pure-ERA descriptive statistics on `List of double`. Invalid, `null`, or under-sized inputs throw `InvalidArgumentError`.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `Stats.sortCopy` | `List of double values` | `List of double` | Returns a sorted copy without mutating input. |
| `Stats.mean` | `List of double values` | `double` | Arithmetic mean (`n >= 1`). |
| `Stats.median` | `List of double values` | `double` | Middle element or average of two middle elements (`n >= 1`). |
| `Stats.variance` | `List of double values` | `double` | Sample variance (`n - 1` denominator; `n >= 2`). |
| `Stats.stdev` | `List of double values` | `double` | Sample standard deviation (`n >= 2`). |
| `Stats.minVal` / `maxVal` / `rangeVal` | `List of double values` | `double` | Minimum, maximum, and `max - min` (`n >= 1`). |
| `Stats.percentile` | `List of double values, double p` | `double` | Linear interpolation for `0.0 <= p <= 100.0` (`n >= 1`). |
| `Stats.covariance` | `List of double xs, List of double ys` | `double` | Sample covariance (`n - 1`; equal length `>= 2`). |
| `Stats.correlation` | `List of double xs, List of double ys` | `double` | Pearson correlation; throws on zero variance. |

---

## 13. `Text` (`use Text`)

Source: `stdlib/text/text.era` — Pure-ERA formatting, inspection, splitting, and edit distance helpers.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `Text.isSpaceCode` | `int code` | `bool` | Checks ASCII whitespace (`32, 9, 10, 13, 11, 12`). |
| `Text.isBlank` | `String text` | `bool` | `true` for `null`, empty, or whitespace-only text. |
| `Text.capitalize` | `String text` | `String` | Uppercases first byte, lowercases the remainder. |
| `Text.titleCase` | `String text` | `String` | Capitalizes each whitespace-delimited word. |
| `Text.padLeft` / `padRight` | `String text, int width, String fill` | `String` | Pads to `width` using `fill` (defaults to `" "` if empty/null). |
| `Text.repeat` | `String text, int count` | `String` | Repeats `text` `count` times; throws `InvalidArgumentError` if `count < 0`. |
| `Text.countOccurrences` | `String text, String sub` | `int` | Non-overlapping occurrence count. |
| `Text.truncate` | `String text, int maxLength, String ellipsis` | `String` | Truncates to `maxLength` including `ellipsis`. |
| `Text.lines` | `String text` | `List of String` | Splits lines handling `\n` and `\r\n`. |
| `Text.words` | `String text` | `List of String` | Splits on runs of ASCII whitespace. |
| `Text.levenshtein` | `String a, String b` | `int` | Byte-level Levenshtein edit distance. |

---

## 14. `Paths` (`use Path`)

Source: `stdlib/path/path.era`

> **Import note:** Import this module with `use Path` *(singular, matching `stdlib/path/path.era`)*, NOT `use Paths`. The static type declared inside the module is named `Paths`.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `Paths.isAlphaCode` | `int code` | `bool` | ASCII `A-Z` or `a-z`. |
| `Paths.hasDrivePrefix` | `String raw` | `bool` | Detects Windows drive prefix (e.g. `C:`). |
| `Paths.isAbsolute` | `String raw` | `bool` | Leading `/` or `\`, or drive prefix followed by `/` or `\`. |
| `Paths.toSlashes` | `String raw` | `String` | Replaces `\` with `/`. |
| `Paths.normalize` | `String raw` | `String` | Unifies slashes and collapses `.` / `..` segments; empty becomes `"."`. |
| `Paths.join` | `String left, String right` | `String` | Joins and normalizes; returns normalized `right` if absolute. |
| `Paths.stripTrailingSlash` | `String normalized` | `String` | Strips trailing `/` while preserving roots (`/` or `C:/`). |
| `Paths.findLastSlash` | `String text` | `int` | Index of last `/` or `-1`. |
| `Paths.basename` | `String raw` | `String` | Final path segment (or root). |
| `Paths.dirname` | `String raw` | `String` | Parent directory (or `.` / root). |
| `Paths.findExtDot` | `String name` | `int` | Index of extension dot (ignoring leading dot) or `-1`. |
| `Paths.stem` | `String raw` | `String` | Basename without extension. |
| `Paths.extension` | `String raw` | `String` | Extension including leading `.`, or `""` if none. |

---

## 15. `IterTools` (`use IterTools`)

Source: `stdlib/itertools/itertools.era`

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `IterTools.rangeStep` | `int start, int stop, int step` | `List of int` | Supports positive or negative `step`; throws `InvalidArgumentError` if `step == 0`. |
| `IterTools.chunkedInts` | `List of int items, int size` | `List of List of int` | Splits into chunks of at most `size`; throws `InvalidArgumentError` if `size <= 0`. |
| `IterTools.takeInts` | `List of int items, int count` | `List of int` | First `count` elements (or empty if `count <= 0`). |
| `IterTools.dropInts` | `List of int items, int count` | `List of int` | Drops first `count` elements (negative `count` treated as `0`). |
| `IterTools.accumulateInts` | `List of int items` | `List of int` | Running prefix sums. |
| `IterTools.reverseInts` | `List of int items` | `List of int` | Returns a reversed copy. |
| `IterTools.zipPairsStr` | `List of String left, List of String right` | `List of List of String` | Pairs elements up to the shorter list length. |

---

## 16. `Test` — `TestReport` & `Assertions` (`use Test`)

Source: `stdlib/test/test.era`

### `TestReport`

Construct via `new TestReport()`:
- `.recordPass() -> void`, `.recordFail(String message) -> void`
- `.passedCount() -> int`, `.failedCount() -> int`, `.totalCount() -> int`
- `.allPassed() -> bool`, `.getFailures() -> List of String`, `.reset() -> void`
- `.summary() -> String` (`"Passed: <p>, Failed: <f>"`)

### `Assertions`

| Method | Parameters | Return Type |
|---|---|---|
| `Assertions.assertEqualInt` | `TestReport report, int expected, int actual, String label` | `bool` |
| `Assertions.assertEqualStr` | `TestReport report, String expected, String actual, String label` | `bool` |
| `Assertions.assertTrue` | `TestReport report, bool condition, String label` | `bool` |
| `Assertions.assertFalse` | `TestReport report, bool condition, String label` | `bool` |
| `Assertions.assertApprox` | `TestReport report, double expected, double actual, double tolerance, String label` | `bool` |

---

## 17. `Graph` & `DiGraph` (`use Graph`)

Source: `stdlib/graph/graph.era` — Undirected (`Graph`) and directed (`DiGraph`) graphs with integer vertices `0..count-1`. Negative vertex counts throw `InvalidArgumentError`; out-of-range vertex IDs throw `IndexOutOfBoundsError`.

| Method | Parameters | Return Type | Availability | Notes |
|---|---|---|---|---|
| `new Graph` / `new DiGraph` | `int count` | `Graph` / `DiGraph` | Both | Initializes `count` vertices. |
| `.size` / `.edgeCount` | — | `int` | Both | Vertex count / edge count. |
| `.addEdge` | `int u, int v` | `void` | Both | Adds unweighted edge (weight `1.0`). |
| `.addWeightedEdge` | `int u, int v, double w` | `void` | Both | Adds weighted edge (`Graph` mirrors `v -> u` when `u != v`). |
| `.hasEdge` | `int u, int v` | `bool` | Both | Checks direct edge `u -> v`. |
| `.neighbors` | `int u` | `List of int` | Both | Copy of adjacent vertex IDs. |
| `.bfs` / `.dfs` | `int start` | `List of int` | Both | Traversal order from `start`. |
| `.shortestDistances` | `int start` | `List of double` | Both | Dijkstra distances (`-1.0` if unreachable; throws `InvalidArgumentError` on negative weight). |
| `.hasCycle` | — | `bool` | Both | Cycle detection (parent-aware DFS for `Graph`, 3-color DFS for `DiGraph`). |
| `.topoSort` | — | `List of int` | `DiGraph` only | Kahn's topological sort; throws `StateError` if graph contains a cycle. |

---

## 18. `Cli` — `CliParser` & `CliArgs` (`use Cli`)

Source: `stdlib/cli/cli.era` (uses `Collections`)

### `CliParser`

Construct via `new CliParser(String name)`. Supports `--flag`, `--flag=true|false`, `--opt val`, `--opt=val`, and `--` end-of-options separator. Unknown flags/options or missing values throw `InvalidArgumentError`.

- `.setDescription(String desc) -> CliParser`
- `.addFlag(String name, String desc) -> CliParser`
- `.addOption(String name, String defaultVal, String desc) -> CliParser`
- `.parse(List of String args) -> CliArgs`
- `.helpText() -> String`

### `CliArgs`

- `.hasFlag(String name) -> bool`
- `.hasOption(String name) -> bool`
- `.getOption(String name, String fallback) -> String`
- `.getPositional() -> List of String`
- `.positionalCount() -> int`
- `.positionalAt(int index) -> String` *(throws `IndexOutOfBoundsError`)*

---

## 19. `Validate` (`use Validate`)

Source: `stdlib/validate/validate.era` — Format predicates return `bool`; `require*` helpers throw `InvalidArgumentError` on failure.

| Method | Parameters | Return Type | Notes |
|---|---|---|---|
| `Validate.isSpaceCode` / `isDigitCode` / `isAlphaCode` / `isAlphaNumCode` | `int code` | `bool` | ASCII character code predicates. |
| `Validate.isBlank` | `String value` | `bool` | `true` for `null`, empty, or whitespace-only text. |
| `Validate.requireNotBlank` | `String value, String fieldName` | `String` | Returns `value` or throws `InvalidArgumentError`. |
| `Validate.requireRangeInt` | `int value, int minVal, int maxVal, String fieldName` | `int` | Inclusive range check. |
| `Validate.requireRangeDouble` | `double value, double minVal, double maxVal, String fieldName` | `double` | Inclusive range check (also rejects `NaN`). |
| `Validate.requireMinLength` | `String value, int minLen, String fieldName` | `String` | Checks `value != null && value.length >= minLen`. |
| `Validate.isEmail` | `String value` | `bool` | Basic local@domain.tld validation (no whitespace, alpha TLD `>= 2`). |
| `Validate.isUrl` | `String value` | `bool` | `http://` or `https://` with valid host and optional port `1..65535`. |
| `Validate.isNumeric` | `String value` | `bool` | Signed integer/decimal with optional `e`/`E` exponent. |

---

## 20. EDK Data Formats: `Ini`, `Toml`, & `Xml` (`edk/modules/era.data/`)

Sources: `edk/modules/era.data/ini.era`, `edk/modules/era.data/toml.era`, `edk/modules/era.data/xml.era` *(alongside existing `csv.era` and `json.era`)*. All parse errors throw `ParseError`.

### `Ini` (`use Ini` or `use era.data.ini`)

- `Ini.parse(String text) -> StringMap<String>` — keys stored as `"key"` (root) or `"section.key"`. Supports `;`/`#` comments, inline comments, and single/double-quoted values.
- `Ini.hasKey(StringMap<String> data, String section, String key) -> bool`
- `Ini.get(StringMap<String> data, String section, String key, String fallback) -> String`
- Helpers: `Ini.makeKey(String section, String key) -> String`, `Ini.unquote(String raw) -> String`, `Ini.stripInlineComment(String raw) -> String`

### `Toml` (`use Toml` or `use era.data.toml`)

- `Toml.parse(String text) -> StringMap<String>` — minimal TOML supporting `[table]` headers, basic/literal strings (`\n`, `\r`, `\t`, `\"`, `\\`), booleans, ints/floats (with `_` stripping), and `#` comments.
- `Toml.hasKey(StringMap<String> doc, String table, String key) -> bool`
- `Toml.getString(StringMap<String> doc, String table, String key, String fallback) -> String`
- `Toml.getInt(StringMap<String> doc, String table, String key, int fallback) -> int`
- `Toml.getDouble(StringMap<String> doc, String table, String key, double fallback) -> double`
- `Toml.getBool(StringMap<String> doc, String table, String key, bool fallback) -> bool`
- Helpers: `Toml.makeKey(String table, String key) -> String`, `Toml.stripComment(String raw) -> String`, `Toml.parseBasicString(String raw, int lineNo) -> String`, `Toml.parseLiteralString(String raw, int lineNo) -> String`, `Toml.parseScalarValue(String raw, int lineNo) -> String`

### `Xml` & `XmlNode` (`use Xml` or `use era.data.xml`)

- `Xml.parse(String source) -> XmlNode` — recursive-descent parser supporting attributes, nested elements, self-closing tags, comments, processing instructions, and `&amp;`/`&lt;`/`&gt;`/`&quot;`/`&apos;` entities.
- `Xml.escape(String raw) -> String`
- `Xml.stringify(XmlNode node) -> String`
- `XmlNode`:
  - `new XmlNode(String tagName)`
  - `.getTag() -> String`, `.getText() -> String`, `.setText(String value) -> XmlNode`
  - `.hasAttr(String name) -> bool`, `.getAttr(String name, String fallback) -> String`, `.setAttr(String name, String value) -> XmlNode`, `.getAttrKeys() -> List of String`
  - `.getChildren() -> List of XmlNode`, `.addChild(XmlNode child) -> XmlNode`, `.findChild(String childTag) -> XmlNode`, `.findChildren(String childTag) -> List of XmlNode`
  - `.toString() -> String` *(delegates to `Xml.stringify`)*

---

## 21. Pure-ERA Python-Library & AI Ecosystem Roadmap (Cosmos, Nebula & Star)

ERA keeps the core compiler (`erac`), runtime (`era`), and `stdlib/` lightweight and pure ERA, while optional data, science, and AI packages ship outside the core as **Nebulae** (packages) loaded into your project's **Cosmos** (environment) with `era load <name>` and imported as **Stars** (modules) via `use` — with **no required external Python process**.

On the `preview-0.2` development branch (unreleased after `v0.3.0`), pure-ERA prototype Nebulae live under `nebulae/` (`space.echo`, `num.numpy`, `data.pandas`, `viz.matplotlib`); heavy native C/C++ backends and the broader catalogue are planned in [docs/plans/NEBULA_CATALOGUE.md](plans/NEBULA_CATALOGUE.md).

| Planned Module | Python Inspiration | Pure-ERA Design Direction | Status |
|---|---|---|---|
| `Vector` & `Matrix` | `numpy` arrays / linear algebra | Typed `List of double` / 2D numeric buffers, dot product, transpose, matrix multiply, element-wise ops (`nebulae/num.numpy/` pure-ERA prototype exists on `preview-0.2`; native C/C++ backend planned) | Prototype (`nebulae/num.numpy/`); native backend planned |
| `Table` | `pandas.DataFrame` | Columnar `Map of String and List` / typed columns, filtering, grouping, summary stats (`nebulae/data.pandas/` pure-ERA prototype exists on `preview-0.2`; Arrow/DuckDB native backend planned) | Prototype (`nebulae/data.pandas/`); native backend planned |
| `Csv` | Python `csv` | Pure-ERA RFC-4180 parser/writer (`edk/modules/era.data/csv.era`) | Implemented in `era.data` (`v0.3.0`) |
| `Json` | Python `json` | Pure-ERA recursive-descent JSON parser/serializer (`edk/modules/era.data/json.era`) | Implemented in `era.data` (`v0.3.0`) |
| `Http` | Python `requests` | Host capability-gated HTTP client (`IVmHost` / host module registry) | Proposed (requires host capability approval) |
| `Ai` | `openai` / `litellm` | Provider-neutral chat & embeddings client built on `Http` + `Json` in pure ERA | Proposed (depends on `Http` & `Json`) |

> **Engineering governance note:** Per [SYNTAX_FREEZE_0.1_2026-12-12.md](decisions/SYNTAX_FREEZE_0.1_2026-12-12.md) and [AGENTS.md](../AGENTS.md), new host network capabilities (`Http`/`Ai`) and any native tensor/SIMD host modules require explicit Product Owner capability and security review before implementation.
