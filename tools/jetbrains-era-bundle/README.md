# IntelliJ IDEA / JetBrains Support for ERA EDK (`0.3.0`)

Use this TextMate bundle to get `.era` syntax highlighting and attach ERA's modular EDK (`edk/modules/`) under IntelliJ IDEA **External Libraries** alongside your project:

1. **Syntax Highlighting (TextMate Bundle):**
   - In IntelliJ IDEA: `Settings -> Editor -> TextMate Bundles -> +` and add this folder (`tools/jetbrains-era-bundle`).
2. **External Libraries (`< ERA EDK 0.3 >` Browser):**
   - Open `File -> Project Structure -> Libraries -> + -> Java / Files` and attach `<era-install-or-repo>/edk/modules`.
   - Every EDK module (`era.base`, `era.data`, `era.logging`, `era.security`, `era.compiler`) appears under **External Libraries** just like JDK modules so you can inspect `.era` standard library APIs directly in IntelliJ IDEA.
