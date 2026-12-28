# The playground

The [playground](https://co-creative.github.io/netdata/playground/) compiles and runs C# with Net.Code.ADONet in your browser, against SQLite. Nothing is installed, and your code and data stay in the page: the compiler, the library and the database all run there, in WebAssembly. Once the page has loaded, it keeps working without a network.

## Run an example

The **Sample** list has the examples of this documentation that print something, and opens with the [quickstart](QUICKSTART.md). An example that runs on an in-memory SQLite database also has a **Try it** link on its own page, which opens it here. **On its page** takes you back to the text around it.

## Write your own code

The editor holds a console program. `Data Source=:memory:` gives it a new, empty SQLite database. **Run**, or Ctrl+Enter, compiles and runs it and shows what it wrote to the console. When it throws, you see the output up to that point, and the exception.

Errors and warnings appear while you type. They include those of the [source generator](SOURCE_GENERATOR.md) for `[MapFromDataRecord]` and of the [SQL analyzer](ANALYZERS.md). Select one to go to its line. A warning does not stop you from running the program.

## Open a SQLite file

**Open SQLite database** makes a temporary copy of a file on your computer, which your code opens as `/finance.db`:

- The original does not change. Your code can change the copy, unless the connection string has `Mode=ReadOnly`.
- The copy is gone when you reload the page.
- The file can be at most 100 MiB, and must be complete: changes that are still in a separate WAL file are not in the copy.

**Try browser storage** opens a separate experiment that keeps a small SQLite database in the browser between visits. It has nothing to do with the examples. Use only test data in it: clearing the site data removes the database.

## Share

**Copy link** copies an address that opens the same sample, or your own code. The code is inside the address itself, so whoever has the link can read it. A database you opened is never part of the link.

## Your own database

The playground only has SQLite. For your own database, the [netsql command](CLI.md) writes the record for a query and checks the SQL of a project.
