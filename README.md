# Dapper.MoCrud

Simple CRUD extension methods for [Dapper](https://github.com/DapperLib/Dapper). It generates `Get`, `GetList`, `GetListPaged`, `Insert`, `Update`, `Delete`, `DeleteList` and `RecordCount` statements from plain POCO classes with sensible defaults, each of which can be overridden with an attribute.

MoCrud is a fork of [Dapper.SimpleCRUD](https://github.com/ericdc1/Dapper.SimpleCRUD) by Eric Coffman and keeps its upstream history (`git merge upstream/master`). It adds a conditions overload of `Get`, partial updates, SQL Server 2012+ paging, Oracle and DB2 dialects, `ILogger` tracing, and a net8.0 build.

[한국어 문서 (Korean)](README.ko.md)

| Package | Contents |
| ------- | -------- |
| [MoCrud.Dapper](https://www.nuget.org/packages/MoCrud.Dapper/) | `Dapper.MoCrud.CrudHelper` – the extension methods |
| [MoCRUD.Dapper.Attributes](https://www.nuget.org/packages/MoCRUD.Dapper.Attributes/) | `Dapper.MoCrud.Attributes` – the mapping attributes (pulled in automatically) |

Targets `net8.0` and `netstandard2.0`. Depends on Dapper 2.1.79 and `Microsoft.Extensions.Logging.Abstractions`.

```sh
dotnet add package MoCrud.Dapper
```

```csharp
using Dapper.MoCrud;              // CrudHelper and the extension methods
using Dapper.MoCrud.Attributes;   // [Table], [Key], [Column], ...
```

All methods extend `IDbConnection` and expect the connection to be open already. Every method takes an optional `IDbTransaction transaction` and `int? commandTimeout`.

## Methods

Synchronous:

| Method | What it does |
| ------ | ------------ |
| `Get<T>(object id)` | One record by primary key. Pass an anonymous object for composite keys: `new { Key1 = 1, Key2 = 2 }` |
| `Get<T>(string conditions, object parameters = null)` | First record matching a raw `where`/`order by` clause |
| `GetAll<T>()` | Every record in the table |
| `GetList<T>(object whereConditions)` | Records matching the properties of an anonymous object (`=` comparisons, `is null` for null values) |
| `GetList<T>(string conditions, object parameters = null)` | Records matching a raw `where`/`order by` clause |
| `GetListPaged<T>(int pageNumber, int rowsPerPage, string conditions, string orderby, object parameters = null)` | One page of records; `pageNumber` starts at 1 |
| `Insert<TEntity>(TEntity entity)` | Inserts and returns the new identity as `int?` |
| `Insert<TKey, TEntity>(TEntity entity)` | Inserts and returns the key as `TKey` (`int`, `long`, `Guid`, `string`, ...) |
| `Update<TEntity>(TEntity entity)` | Updates every updatable column, matching on the key |
| `Update<TEntity>(TEntity entity, IEnumerable<string> properties)` | Updates only the listed properties |
| `Delete<TEntity>(TEntity entity)` | Deletes the record whose key matches the entity |
| `Delete<TEntity>(object id)` | Deletes by primary key |
| `DeleteList<TEntity>(object whereConditions)` | Deletes records matching an anonymous object; an object without properties throws |
| `DeleteList<T>(string conditions, object parameters = null)` | Deletes records matching a raw clause; the clause must start with `where` |
| `RecordCount<T>(string conditions = "", object parameters = null)` | Count of records matching a raw clause (all records when empty) |
| `RecordCount<T>(object whereConditions)` | Count of records matching an anonymous object |

Asynchronous – the same methods with an `Async` suffix return `Task`:

`GetAsync` (both overloads), `GetAllAsync` (also reachable as the parameterless `GetListAsync<T>()`), `GetListAsync` (both overloads), `GetListPagedAsync`, `InsertAsync` (both overloads), `UpdateAsync` (both overloads, with an extra `CancellationToken? token`), `DeleteAsync` (both overloads), `DeleteListAsync` (both overloads), `RecordCountAsync` (both overloads).

Mind one difference: `GetListPagedAsync` orders its optional parameters as `(pageNumber, rowsPerPage, conditions = "", parameters = null, orderby = "")`, whereas the synchronous `GetListPaged` takes `(pageNumber, rowsPerPage, conditions, orderby, parameters = null)`. Passing a string in the `parameters` position throws `ArgumentException` rather than silently ignoring the order; use named arguments to be safe.

Configuration:

| Method | What it does |
| ------ | ------------ |
| `CrudHelper.SetDialect(CrudHelper.Dialect)` / `GetDialect()` | Choose the SQL flavour; see [Database dialects](#database-dialects) |
| `CrudHelper.SetTableNameResolver(...)` / `SetColumnNameResolver(...)` | Replace the name mapping; see [Custom resolvers](#custom-table-and-column-name-resolvers) |
| `CrudHelper.SetLogger(ILogger)` | Trace the generated SQL; see [Logging](#logging) |
| `CrudHelper.ClearCache()` | Drop the cached SQL and resolved names (the setters above do this themselves) |

## Conventions

- **Table name** – the class name, overridden by `[Table("Name")]`. `[Table("Name", Schema = "dbo")]` adds the schema.
- **Column name** – the property name, overridden by `[Column("Name")]`. Property names in a where object are mapped through `[Column]` as well.
- **Primary key** – every property marked `[Key]` or `[ExplicitKey]`; when there is none, the property named `Id` (case-insensitive). Several key properties form a composite key.
- **Columns** – every property of a simple type (primitives, `string`, `decimal`, `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `byte[]`, `DateOnly`/`TimeOnly` on .NET 6+, enums and their nullable forms), plus properties that implement `IConvertible` or carry `[Key]`/`[Column]`, plus anything marked `[Editable(true)]`. Other complex types (lists, navigation properties) are left out.
- **Insert** skips a `[Key]` unless it is marked `[Required]` or is a `Guid`/`string`; an `[ExplicitKey]` is always inserted. An empty `Guid` key is filled with a sequential GUID before the insert. When an integral key is not part of the insert, the identity generated by the database is read back and returned (whatever value the entity held); when the key is inserted, the entity's own value is returned.
- **Update** skips the key, `[ReadOnly(true)]`, `[IgnoreUpdate]`, `[NotMapped]` and `[Editable(false)]` properties and matches on the key.
- **Null values** in a where object become `column is null`.

## Attributes

`Dapper.MoCrud.Attributes` provides the attributes below. They are matched by name, so the equivalents from `System.ComponentModel.DataAnnotations` (`[Key]`, `[Required]`, `[Editable]`), `System.ComponentModel.DataAnnotations.Schema` (`[Table]`, `[Column]`, `[NotMapped]`) and `System.ComponentModel` (`[ReadOnly]`) work the same way.

| Attribute | Target | Effect |
| --------- | ------ | ------ |
| `[Table("name", Schema = "schema")]` | class | Table (and schema) name |
| `[Column("name")]` | property | Column name; the select aliases it back to the property name |
| `[Key]` | property | Primary key. Excluded from inserts unless `[Required]` or of type `Guid`/`string` |
| `[Required]` | property | Together with `[Key]`: the key is inserted with the value you set (no identity) |
| `[Editable(false)]` | property | Excluded from select, insert and update (computed properties) |
| `[Editable(true)]` | property | Forces a complex-typed property into the generated SQL |
| `[ReadOnly(true)]` | property | Selected, but excluded from insert and update (e.g. `CreatedDate` with a database default) |
| `[IgnoreSelect]` | property | Excluded from selects |
| `[IgnoreInsert]` | property | Excluded from inserts |
| `[IgnoreUpdate]` | property | Excluded from updates |
| `[NotMapped]` | property | Excluded from everything |
| `[ExplicitKey]` | property | Primary key whose value you assign: always inserted, used for lookups, never updated. Equivalent to `[Key]` + `[Required]` |

## Examples

```csharp
[Table("Users")]
public class User
{
    [Key]
    public int Id { get; set; }
    [Column("strFirstName")]
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public int Age { get; set; }
    public DayOfWeek? ScheduledDayOff { get; set; }

    [ReadOnly(true)]
    public DateTime CreatedDate { get; set; }          // selected, never written

    [Editable(false)]
    public string FullName => FirstName + " " + LastName;   // not a column
    public List<User> Friends { get; set; }                  // complex type, ignored
}
```

### Get

```csharp
var user = connection.Get<User>(1);
// Select [Id],[strFirstName] as [FirstName],[LastName],[Age],[ScheduledDayOff],[CreatedDate] from [Users] where [Id] = @Id

var first = connection.Get<User>("where [LastName] = @LastName order by [Age]", new { LastName = "Smith" });
```

`Get<T>(string)` is the overload the compiler picks for any string argument, including a string primary key. A string that does not start with a SQL clause keyword (`where`, `order by`, `join`, ...) is therefore treated as a key value and looked up with a parameter, never concatenated into the SQL:

```csharp
public class City { [Key] public string Name { get; set; } public int Population { get; set; } }

var city = connection.Get<City>("Morgantown");     // Select ... from [City] where [Name] = @Name
```

Composite keys take an anonymous object:

```csharp
var row = connection.Get<KeyMaster>(new { Key1 = 1, Key2 = 2 });
connection.Delete<KeyMaster>(new { Key1 = 1, Key2 = 2 });
```

### GetList, GetAll, RecordCount

```csharp
var all        = connection.GetAll<User>();
var tens       = connection.GetList<User>(new { Age = 10 });
// Select ... from [Users] where [Age] = @Age
var noDayOff   = connection.GetList<User>(new { ScheduledDayOff = (DayOfWeek?)null });
// Select ... from [Users] where [ScheduledDayOff] is null
var smiths     = connection.GetList<User>("where [Age] = @Age or [LastName] like @Name", new { Age = 10, Name = "%Smith%" });

int count      = connection.RecordCount<User>();                                   // every row
int adults     = connection.RecordCount<User>("where [Age] >= @Age", new { Age = 18 });
int tensCount  = connection.RecordCount<User>(new { Age = 10 });
```

The `string conditions` overloads append your text to the generated select as-is. Use parameters for values; never concatenate user input into the clause.

### GetListPaged

```csharp
var page = connection.GetListPaged<User>(2, 10, "where [Age] > @Age", "[LastName] desc", new { Age = 20 });
```

`pageNumber` starts at 1. `orderby` defaults to the first key column and, like `conditions`, is raw SQL. The paging statement depends on the dialect: `ROW_NUMBER()` for SQL Server, `OFFSET ... FETCH` for SQL Server 2012, `LIMIT/OFFSET` for PostgreSQL, SQLite and MySQL, `ROWNUM` for Oracle and `row_number() over` for DB2.

### Insert

```csharp
int? id   = connection.Insert(new User { FirstName = "Ann", LastName = "Lee", Age = 30 });
// insert into [Users] ([strFirstName], [LastName], [Age], [ScheduledDayOff]) values (@FirstName, @LastName, @Age, @ScheduledDayOff);
// SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS [id]

long bigId = connection.Insert<long, BigCar>(new BigCar { Make = "Big", Model = "Car" });
Guid guid  = connection.Insert<Guid, GuidEntity>(new GuidEntity { Name = "x" });   // key generated when Guid.Empty
string key = connection.Insert<string, City>(new City { Name = "Morgantown", Population = 31000 });
```

Keys you assign yourself must be marked `[ExplicitKey]` (or `[Key]` together with `[Required]`, or be a `Guid`/`string`), otherwise the key column is left out of the insert and the database-generated identity is returned instead.

### Update

```csharp
user.Age = 31;
connection.Update(user);
// update [Users] set [strFirstName] = @FirstName, [LastName] = @LastName, [Age] = @Age, [ScheduledDayOff] = @ScheduledDayOff where [Id] = @Id

connection.Update(user, new[] { "Age" });
// update [Users] set [Age] = @Age where [Id] = @Id
```

The `properties` list is matched case-sensitively against property names; names that do not exist are ignored.

### Delete and DeleteList

```csharp
connection.Delete(user);                       // delete from [Users] where [Id] = @Id
connection.Delete<User>(1);
connection.DeleteList<User>(new { Age = 10 });                              // Delete from [Users] where [Age] = @Age
connection.DeleteList<User>("where [Age] < @Age", new { Age = 18 });
```

`DeleteList` refuses to run without a filter: an anonymous object with no properties (or `null`) throws `ArgumentException`, and the string overload requires the clause to start with `where`. To delete every row say so explicitly, e.g. `DeleteList<User>("where 1 = 1")`.

### Async

```csharp
var user   = await connection.GetAsync<User>(1);
var users  = await connection.GetListAsync<User>(new { Age = 30 });
var all    = await connection.GetListAsync<User>();
int? id    = await connection.InsertAsync(new User { FirstName = "Eve", LastName = "Kim", Age = 28 });
await connection.UpdateAsync(user, token: cancellationToken);
await connection.UpdateAsync(user, new[] { "Age" }, token: cancellationToken);
await connection.DeleteAsync(user);
await connection.DeleteListAsync<User>("where [Age] < @Age", new { Age = 18 });
int count  = await connection.RecordCountAsync<User>();
```

### Interfaces and base classes

The write methods accept the entity through an interface or base class variable:

- Through an **interface**, the SQL is generated for the entity's runtime type.
- Through a **base class** (or any narrower type), the columns come from the static type and the table and key from the runtime type. `Insert<int?, UserSettings>(user)` therefore inserts only the columns `UserSettings` declares – handy for partial inserts and updates.

```csharp
INameColumn entity = new UserWithName { ... };
connection.Insert(entity);
connection.Update(entity, new[] { "Name" });
connection.Delete(entity);
```

## Database dialects

```csharp
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);       // default; ROW_NUMBER paging
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer2012);   // OFFSET ... FETCH paging
CrudHelper.SetDialect(CrudHelper.Dialect.PostgreSQL);
CrudHelper.SetDialect(CrudHelper.Dialect.SQLite);
CrudHelper.SetDialect(CrudHelper.Dialect.MySQL);
CrudHelper.SetDialect(CrudHelper.Dialect.Oracle);
CrudHelper.SetDialect(CrudHelper.Dialect.DB2);
```

| Dialect | Identifier quoting | Parameter prefix | Identity read-back |
| ------- | ------------------ | ---------------- | ------------------ |
| SQLServer, SQLServer2012 | `[name]` | `@` | `SCOPE_IDENTITY()` |
| PostgreSQL | `"name"` (case preserved) | `@` | `LASTVAL()` |
| SQLite | `"name"` | `@` | `LAST_INSERT_ROWID()` |
| MySQL | `` `name` `` | `@` | `LAST_INSERT_ID()` |
| Oracle | `"name"` (case preserved) | `:` | none – assign the key yourself |
| DB2 | unquoted | `@` | `IDENTITY_VAL_LOCAL()` |

The dialect is process-wide static state: set it once at start-up, before the first query. Changing it (or a resolver) clears the SQL cache, but it is not safe to switch while other threads are issuing queries.

## Custom table and column name resolvers

Implement `CrudHelper.ITableNameResolver` and/or `CrudHelper.IColumnNameResolver`, or derive from the default `CrudHelper.TableNameResolver` / `CrudHelper.ColumnNameResolver`. The resolver returns the identifier exactly as it should appear in SQL, so quote it with `CrudHelper.Encapsulate` when needed.

```csharp
public class SnakeCaseResolver : CrudHelper.ITableNameResolver, CrudHelper.IColumnNameResolver
{
    public string ResolveTableName(Type type) => CrudHelper.Encapsulate(ToSnakeCase(type.Name));
    public string ResolveColumnName(PropertyInfo property) => CrudHelper.Encapsulate(ToSnakeCase(property.Name));
}

var resolver = new SnakeCaseResolver();
CrudHelper.SetTableNameResolver(resolver);
CrudHelper.SetColumnNameResolver(resolver);
```

Whenever the resolved column name differs from the property name, the generated select aliases it back (`colstringstrangeword as [StrangeWord]`), so results map without further configuration.

## Logging

```csharp
CrudHelper.SetLogger(loggerFactory.CreateLogger("Dapper.MoCrud"));
```

Every generated statement is logged at `Trace` level. When a debugger is attached the statements are also written to `System.Diagnostics.Trace`.

## Model generator

`Dapper.MoCRUD.ModelGenerator` holds a T4 template (`ModelGenerator.tt.pp`) that reads a SQL Server schema and writes one class per table with `[Table]`, `[Key]` and `[Column]` attributes. It targets SQL Server only and is maintained as-is from the upstream project.

## Tests

`Dapper.MoCRUDTests` is a console runner (`net8.0` and `net472`). By default it creates a SQLite database and runs every test against it; the SQL Server, PostgreSQL, MySQL and DB2 runs are commented out in `Program.cs` because they need a server.

```sh
dotnet run --project Dapper.MoCRUDTests -c Release -f net8.0
```

## License

Apache-2.0 – see [License.txt](License.txt). The original Dapper.SimpleCRUD is copyright Eric Coffman.
