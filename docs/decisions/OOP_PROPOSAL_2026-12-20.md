# Decision: Strong Object-Oriented Programming in ERA ("strong, not strict")

**Status:** Accepted (product owner, in chat, 2026-12-20). Decisions O1–O7 are accepted as recommended in Section 6. Not implemented yet; work starts with Phase A.
**Date:** 2026-12-20
**Author:** Claude (drafted for the product owner)
**Decision owner:** Product owner

## 1. What "strong, not strict" means

- **Strong:** ERA has the full set of object-oriented tools a learner will meet in Java, C#, Kotlin, TypeScript, and Python: types with private data, interfaces, inheritance, abstract types, overriding, and enums. Learning them in ERA should transfer directly.
- **Not strict:** ERA does not force everything into a class the way Java does. Free functions, small scripts, and `function main` outside a type stay valid. Composition (a type that *has* another type) is taught before inheritance (a type that *is* another type).

## 2. What ERA has today (checked on 2026-12-20)

This program compiles and runs on the current branch and prints `hi 8`:

```era
type Box of T {
    T item;
    Box using T item {
        set item = item;
    }
    function get returns T {
        return this.item;
    }
}
type Main {
    static function twice using int x returns int {
        return x * 2;
    }
    function main {
        Box of String b = new Box of String using "hi";
        print b.get(), Main.twice(4);
    }
}
```

| Feature | Status |
|---|---|
| `type` with fields and methods | Yes |
| Constructors (`Box using T item { … }`) and `new` | Yes |
| `this` | Yes |
| `static` functions | Yes |
| User-defined generic types (`Box of T`) | Yes |
| Function values and closures | Yes (`EraClosureObj` in the heap) |
| Typed `try`/`catch` with an error family (`Error`, `RuntimeError`, …) | Yes, but the error types are separate types, not a real inheritance tree |
| Visibility (`private`, `public`, `protected`) | No; every member is visible. The words are reserved. |
| Interfaces, inheritance, `override`, `super`, `abstract` | No; the words are reserved |
| `enum`, `match` | No; the words are reserved |

## 3. Proposed features

### 3.1 Visibility

```era
type Account {
    private double balance;

    function deposit using double amount {
        if amount <= 0 {
            throw new InvalidArgumentError("Amount must be positive");
        }
        set balance = balance + amount;
    }

    function getBalance returns double {
        return balance;
    }
}
```

- `private` members are visible only inside the type.
- `protected` members are also visible in types that extend it.
- Members without a keyword are public. This matches today's behaviour, so no existing program breaks.

### 3.2 Interfaces

```era
interface Shape {
    function area returns double;
    function name returns String;
}

type Circle implements Shape {
    double radius;
    Circle using double radius { set radius = radius; }
    function area returns double { return 3.14159 * radius * radius; }
    function name returns String { return "circle"; }
}
```

- A type can implement several interfaces.
- The compiler reports any missing method with the interface's name and the method's signature.

### 3.3 Inheritance, `override`, and `super`

```era
type Animal {
    protected String name;
    Animal using String name { set name = name; }
    function speak returns String { return name + " makes a sound"; }
}

type Dog extends Animal {
    Dog using String name { super using name; }
    override function speak returns String { return name + " barks"; }
}
```

- Single inheritance only (one parent), the same as Java, C#, and Kotlin. Several interfaces are allowed.
- `override` is required when replacing a parent method, so a typo in the method name is a compile error instead of a silent new method.
- `super using …` calls the parent constructor; `super.speak()` calls the parent method.
- `final type` (or `final function`) cannot be extended or overridden.

### 3.4 Abstract types

```era
abstract type Vehicle {
    abstract function wheels returns int;
    function describe returns String { return "Has " + wheels() + " wheels"; }
}
```

An abstract type cannot be created with `new`; a type that extends it must implement every abstract method.

### 3.5 Enums

```era
enum Color { Red, Green, Blue }

Color c = Color.Green;
print c.name, c.ordinal;      // Green 1
loop each Color k in Color.values() { print k; }
```

Later, enums can carry fields and constructors, as in Java.

### 3.6 Type checks and casts

```era
if shape is Circle {
    Circle c = shape as Circle;
    print c.radius;
}
```

### 3.7 `match` (later phase)

```era
String label = match color {
    Red -> "stop",
    Green -> "go",
    Blue -> "calm"
};
```

- Over an enum, the compiler checks that every case is handled.
- Matching on types (`Circle c -> …`) follows once interfaces and inheritance exist.

### 3.8 Standard object methods

- `toString` is used by `print` and string joining.
- `equals` and `hash` are used by `Map` and `Set`.
- Every type gets default versions, which it can override.

### 3.9 Errors become a real family

With inheritance, `stdlib/errors/errors.era` becomes a proper tree (`IndexOutOfBoundsError extends RuntimeError extends Exception extends Error`), so `catch RuntimeError` also catches every kind of runtime error, as in Java and C#.

## 4. Runtime and bytecode impact

- **Method tables.** Each type gets a *vtable* (its list of methods in order), built at load time; a type's fields come after its parent's fields.
- **Interfaces.** Interface calls use interface tables, looked up once per call site and cached.
- **New instructions.** Virtual call, interface call, type test (`is`), and checked cast (`as`).
- **New version.** These need a new `.erab` version. It should be designed together with the C runtime proposal ([C_RUNTIME_PROPOSAL_2026-12-20.md](C_RUNTIME_PROPOSAL_2026-12-20.md)) so both runtimes implement the same thing once.
- **No cost to free functions.** Plain function calls and `static` calls stay direct, so code that does not use OOP pays nothing.

## 5. Plan

| Phase | Features | Done when |
|---|---|---|
| A | `private`/`protected`, interfaces, enums, `is`/`as`, `toString`/`equals`/`hash` | Tests for each feature; existing 144 core tests still pass |
| B | `extends`, `override`, `super`, `abstract`, `final`; error types become a real tree | Tests, including catching a parent error type |
| C | `match` on enums and types; generic constraints (`Box of T where T is Comparable`) | Tests, including the check that every case is handled |

Each phase updates the beginner's guide, the Learn page, and the keyword lists in the editor tools.

## 6. Decisions (accepted 2026-12-20 as recommended)

| # | Decision | Recommendation |
|---|---|---|
| O1 | Approve "strong, not strict" as defined in Section 1 | Approve |
| O2 | Members are public unless marked `private`/`protected` | Yes (no existing code breaks) |
| O3 | Single inheritance plus several interfaces | Yes |
| O4 | `override` is required | Yes |
| O5 | Types can be extended unless `final` (Java style), or are closed unless `open` (Kotlin style) | Extendable unless `final`: simpler to learn first |
| O6 | Syntax: `extends` / `implements` / `interface` / `enum` / `match`, as sketched above | Approve; these words are already reserved |
| O7 | Order of phases A → B → C | Approve |
