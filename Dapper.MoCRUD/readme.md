# Dapper.MoCrud

Simple CRUD extension methods for [Dapper](https://github.com/DapperLib/Dapper). Generates `Get`, `GetList`, `GetListPaged`, `Insert`, `Update`, `Delete`, `DeleteList` and `RecordCount` statements from POCO classes and attributes, so you stop writing the same SQL over and over.

A fork of [Dapper.SimpleCRUD](https://github.com/ericdc1/Dapper.SimpleCRUD). Full documentation: [github.com/idas4you/Dapper.MoCRUD](https://github.com/idas4you/Dapper.MoCRUD) (English and Korean).

## Features

- **Generated SQL** - select / insert / update / delete from POCO classes
- **Sync and async** - every method has an `Async` counterpart
- **Dialects** - SQL Server, SQL Server 2012+, PostgreSQL, SQLite, MySQL, Oracle, DB2
- **Paging** - server-side paging via `GetListPaged`
- **Partial update** - update only the properties you list
- **Composite keys** - several `[Key]` properties
- **Interfaces** - pass entities through interface or base class variables
- **Custom resolvers** - swap table/column naming with `ITableNameResolver` / `IColumnNameResolver`
- **ILogger** - generated SQL traced through `Microsoft.Extensions.Logging`
- **net8.0 / netstandard2.0**

## Install

```sh
dotnet add package MoCrud.Dapper
```

## Quick start

### 1. Define an entity

```csharp
using Dapper.MoCrud.Attributes;

[Table("Users")]
public class User
{
    [Key]
    public int Id { get; set; }
    public string Name { get; set; }
    public int Age { get; set; }

    [ReadOnly(true)]
    public DateTime CreatedDate { get; set; }   // selected, never inserted or updated
}
```

Without attributes the table is the class name and the key is the property named `Id`.

### 2. Pick the dialect once at start-up (default: SQL Server)

```csharp
using Dapper.MoCrud;

CrudHelper.SetDialect(CrudHelper.Dialect.SQLite);
```

### 3. Use the extension methods on an open connection

```csharp
// Get by key
var user = connection.Get<User>(1);

// Get by conditions (first match)
var alice = connection.Get<User>("where Name = @Name", new { Name = "Alice" });

// GetList - anonymous object (null values become "is null")
var users = connection.GetList<User>(new { Age = 30 });

// GetList - raw where clause
var adults = connection.GetList<User>("where Age > @Age", new { Age = 20 });

// GetAll
var all = connection.GetAll<User>();

// GetListPaged (pageNumber starts at 1, conditions, orderBy)
var page = connection.GetListPaged<User>(1, 10, "where Age > 20", "Name");

// Insert - returns the new identity
int? newId = connection.Insert(new User { Name = "Bob", Age = 25 });

// Insert - choose the key type
long bigId = connection.Insert<long, User>(new User { Name = "Bob", Age = 25 });

// Update - all updatable properties
connection.Update(user);

// Update - listed properties only
connection.Update(user, new[] { "Name", "Age" });

// Delete - by entity or by key
connection.Delete(user);
connection.Delete<User>(1);

// DeleteList - needs a filter; an empty object throws, the clause must start with "where"
connection.DeleteList<User>(new { Age = 30 });
connection.DeleteList<User>("where Age < @Age", new { Age = 18 });

// RecordCount
int count = connection.RecordCount<User>("where Age > @Age", new { Age = 20 });
```

`Get<T>(string)` treats a string that does not start with a SQL clause keyword as a string primary key and looks it up with a parameter, so `connection.Get<City>("Morgantown")` is safe.

### 4. Async

```csharp
var user  = await connection.GetAsync<User>(1);
var users = await connection.GetListAsync<User>(new { Age = 30 });
var all   = await connection.GetListAsync<User>();          // async GetAll
int? id   = await connection.InsertAsync(new User { Name = "Eve", Age = 28 });
await connection.UpdateAsync(user, token: cancellationToken);
await connection.DeleteAsync(user);
int count = await connection.RecordCountAsync<User>();
```

Note: `GetListPagedAsync(pageNumber, rowsPerPage, conditions, parameters, orderby)` orders its optional parameters differently from the sync `GetListPaged(pageNumber, rowsPerPage, conditions, orderby, parameters)`. Use named arguments.

## Attributes

The attributes live in `Dapper.MoCrud.Attributes`; the same-named attributes from `System.ComponentModel.DataAnnotations` work too.

| Attribute | Target | Effect |
|---|---|---|
| `[Table("name", Schema = "schema")]` | class | Table and schema name |
| `[Column("name")]` | property | Column name |
| `[Key]` | property | Primary key; left out of inserts unless `[Required]` or a `Guid`/`string` |
| `[Required]` | property | With `[Key]`: insert the key value you assign (no identity) |
| `[Editable(false)]` | property | Excluded from select, insert and update |
| `[Editable(true)]` | property | Include a complex-typed property |
| `[ReadOnly(true)]` | property | Selected, excluded from insert and update |
| `[IgnoreSelect]` | property | Excluded from select |
| `[IgnoreInsert]` | property | Excluded from insert |
| `[IgnoreUpdate]` | property | Excluded from update |
| `[NotMapped]` | property | Excluded from all SQL |
| `[ExplicitKey]` | property | Declared for compatibility only, not evaluated yet; use `[Key]` + `[Required]` |

## Dialects

```csharp
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);       // default
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer2012);   // OFFSET-FETCH paging
CrudHelper.SetDialect(CrudHelper.Dialect.PostgreSQL);
CrudHelper.SetDialect(CrudHelper.Dialect.SQLite);
CrudHelper.SetDialect(CrudHelper.Dialect.MySQL);
CrudHelper.SetDialect(CrudHelper.Dialect.Oracle);          // no identity read-back, assign keys yourself
CrudHelper.SetDialect(CrudHelper.Dialect.DB2);
```

The dialect is process-wide; set it before the first query. Changing it clears the SQL cache (`CrudHelper.ClearCache()` does the same on demand).

## Custom resolvers

```csharp
public class SnakeCaseTableNameResolver : CrudHelper.ITableNameResolver
{
    public string ResolveTableName(Type type)
    {
        return CrudHelper.Encapsulate(ToSnakeCase(type.Name));
    }
}

CrudHelper.SetTableNameResolver(new SnakeCaseTableNameResolver());
CrudHelper.SetColumnNameResolver(new MyColumnNameResolver());
```

## Logging

```csharp
CrudHelper.SetLogger(loggerFactory.CreateLogger("Dapper.MoCrud"));
```

Generated SQL is logged at `Trace` level.

## License

Apache-2.0 - see [License.txt](https://github.com/idas4you/Dapper.MoCRUD/blob/master/License.txt).
