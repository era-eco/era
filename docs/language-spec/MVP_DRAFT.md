# ERA Language Specification (2026-12-11 Architecture)

**Status:** Approved baseline language scope ([ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md](../decisions/ERA_SYNTAX_AND_RUNTIME_PIVOT_2026-12-11.md))

## 1. Lexical Elements

- **Keywords:** `type`, `function`, `using`, `and`, `set`, `returns`, `return`, `use`, `new`, `if`, `else`, `loop`, `print`, `true`, `false`, `null`.
- **Built-in types:** `int` (64-bit signed integer in Beta v0.1), `float` (64-bit IEEE float, reserved), `bool`, `String` (immutable UTF-8 string), `List` (64-bit dynamic list / `List<T>`), `void`.
- **Comments:** `// line comment` and `/* block comment */`.
- **Statement terminators:** Semicolon `;` is accepted on every statement and optional when followed by a newline.

## 2. Grammar (EBNF Summary)

```ebnf
Program       := { UseDecl | TypeDecl | FunctionDecl } EOF ;
UseDecl       := "use" Ident { ("." | "\\") Ident } [ ";" ] ;

TypeDecl      := "type" Ident "{" { FieldDecl | Constructor | FunctionDecl | Stmt } "}" ;
FieldDecl     := TypeRef Ident [ ";" ] ;
Constructor   := Ident [ "using" ParamList ] Block ;
FunctionDecl  := "function" Ident [ "using" ParamList ] [ "returns" TypeRef ] Block ;

ParamList     := Param { ( "," | "and" ) Param } ;
Param         := [ TypeRef ] Ident ;
TypeRef       := Ident [ "<" TypeRef ">" ] ;

Block         := "{" { Stmt } "}" ;
Stmt          := ReturnStmt | PrintStmt | IfStmt | LoopStmt | SetStmt
               | TypedVarDecl | AssignOrExprStmt ;

SetStmt       := "set" Ident "=" Expr [ ";" ] ;
TypedVarDecl  := TypeRef Ident "=" Expr [ ";" ] ;
ReturnStmt    := "return" [ Expr ] [ ";" ] ;
PrintStmt     := "print" Expr [ ";" ] ;
IfStmt        := "if" Expr Block { "else" ( IfStmt | Block ) } ;
LoopStmt      := "loop" ( VarInit ";" Expr ";" Stmt | Expr ) Block ;
```

## 3. Core Language Rules

### Functions & Static Type Inference
- `function add using a , b and c { d = a + b + c; print c; }`
  - Parameters without explicit types are statically inferred from operator constraints and call sites at compile time (monomorphized per concrete call signature).
  - First assignment `d = a + b + c;` declares `d` with the static type of `a + b + c`. Reassignment validates type compatibility.
  - Omitting `returns` infers `void` when no `return expr;` is present, or infers the returned expression's static type.

### Classes (`type`) & Constructors
- `type Car { int number; String name; Car using name and number { set number = number; set name = name; } }`
  - `type` declares a heap-allocated class whose metadata is stored in `.ern` and loaded at program startup.
  - `set <field> = <expr>;` writes to the instance field even when parameter names match field names.
  - Instantiation supports both `new Car using "BMW" and 256` and `new Car("BMW", 256)`.
  - Zero-argument methods/actions may be called with or without parentheses: `car.describe;` or `car.describe();`.

### Multi-File Projects & Application Entry
- Compiler accepts a single `.era` file or a project directory. Subfolder files such as `\service\service.era` register under package `service` and are available directly or via `use service;`.
- Program entry resolves in order: `type Application` (executing direct body statements or `function start`/`function main`) or standalone `function main`.
