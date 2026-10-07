# Dapper.MoCrud

[Dapper](https://github.com/DapperLib/Dapper)용 CRUD 확장 메서드입니다. 평범한 POCO 클래스에서 `Get`, `GetList`, `GetListPaged`, `Insert`, `Update`, `Delete`, `DeleteList`, `RecordCount` SQL을 자동으로 만들어 주며, 기본 규칙은 어트리뷰트로 바꿀 수 있습니다.

MoCrud는 Eric Coffman의 [Dapper.SimpleCRUD](https://github.com/ericdc1/Dapper.SimpleCRUD)를 포크한 프로젝트이고 원본 히스토리를 유지합니다(`git merge upstream/master`). 조건절 `Get` 오버로드, 부분 업데이트, SQL Server 2012+ 페이징, Oracle·DB2 dialect, `ILogger` 추적, net8.0 빌드가 추가되었습니다.

[English README](README.md)

| 패키지 | 내용 |
| ------ | ---- |
| [MoCrud.Dapper](https://www.nuget.org/packages/MoCrud.Dapper/) | `Dapper.MoCrud.CrudHelper` – 확장 메서드 |
| [MoCRUD.Dapper.Attributes](https://www.nuget.org/packages/MoCRUD.Dapper.Attributes/) | `Dapper.MoCrud.Attributes` – 매핑 어트리뷰트 (자동으로 함께 설치됨) |

대상 프레임워크는 `net8.0`과 `netstandard2.0`이며 Dapper 2.1.79와 `Microsoft.Extensions.Logging.Abstractions`에 의존합니다.

```sh
dotnet add package MoCrud.Dapper
```

```csharp
using Dapper.MoCrud;              // CrudHelper와 확장 메서드
using Dapper.MoCrud.Attributes;   // [Table], [Key], [Column], ...
```

모든 메서드는 `IDbConnection`의 확장 메서드이며 연결이 이미 열려 있어야 합니다. 모든 메서드가 선택 인자 `IDbTransaction transaction`과 `int? commandTimeout`을 받습니다.

## 메서드

동기:

| 메서드 | 동작 |
| ------ | ---- |
| `Get<T>(object id)` | 기본 키로 한 건 조회. 복합 키는 익명 객체로: `new { Key1 = 1, Key2 = 2 }` |
| `Get<T>(string conditions, object parameters = null)` | 원시 `where`/`order by` 절에 맞는 첫 건 |
| `GetAll<T>()` | 테이블 전체 |
| `GetList<T>(object whereConditions)` | 익명 객체의 속성과 일치하는 행 (`=` 비교, null 값은 `is null`) |
| `GetList<T>(string conditions, object parameters = null)` | 원시 `where`/`order by` 절에 맞는 행 |
| `GetListPaged<T>(int pageNumber, int rowsPerPage, string conditions, string orderby, object parameters = null)` | 한 페이지 조회. `pageNumber`는 1부터 |
| `Insert<TEntity>(TEntity entity)` | 삽입 후 새 identity 값을 `int?`로 반환 |
| `Insert<TKey, TEntity>(TEntity entity)` | 삽입 후 키를 `TKey`로 반환 (`int`, `long`, `Guid`, `string` 등) |
| `Update<TEntity>(TEntity entity)` | 키를 기준으로 갱신 가능한 모든 컬럼 갱신 |
| `Update<TEntity>(TEntity entity, IEnumerable<string> properties)` | 지정한 속성만 갱신 |
| `Delete<TEntity>(TEntity entity)` | 엔티티의 키와 일치하는 행 삭제 |
| `Delete<TEntity>(object id)` | 기본 키로 삭제 |
| `DeleteList<TEntity>(object whereConditions)` | 익명 객체와 일치하는 행 삭제. 속성이 없는 객체는 예외 |
| `DeleteList<T>(string conditions, object parameters = null)` | 원시 절과 일치하는 행 삭제. 절은 `where`로 시작해야 함 |
| `RecordCount<T>(string conditions = "", object parameters = null)` | 원시 절과 일치하는 행 수 (비우면 전체) |
| `RecordCount<T>(object whereConditions)` | 익명 객체와 일치하는 행 수 |

비동기 – 같은 메서드에 `Async` 접미사가 붙고 `Task`를 반환합니다:

`GetAsync`(두 오버로드), `GetAllAsync`(인자 없는 `GetListAsync<T>()`로도 호출 가능), `GetListAsync`(두 오버로드), `GetListPagedAsync`, `InsertAsync`(두 오버로드), `UpdateAsync`(두 오버로드, `CancellationToken? token` 추가), `DeleteAsync`(두 오버로드), `DeleteListAsync`(두 오버로드), `RecordCountAsync`(두 오버로드).

한 가지 차이에 주의하세요. `GetListPagedAsync`의 선택 인자 순서는 `(pageNumber, rowsPerPage, conditions = "", parameters = null, orderby = "")`이고, 동기 `GetListPaged`는 `(pageNumber, rowsPerPage, conditions, orderby, parameters = null)`입니다. `parameters` 자리에 문자열을 넘기면 정렬이 조용히 무시되는 대신 `ArgumentException`이 발생합니다. 명명된 인자를 쓰는 편이 안전합니다.

설정:

| 메서드 | 동작 |
| ------ | ---- |
| `CrudHelper.SetDialect(CrudHelper.Dialect)` / `GetDialect()` | SQL 방언 선택. [데이터베이스 dialect](#데이터베이스-dialect) 참고 |
| `CrudHelper.SetTableNameResolver(...)` / `SetColumnNameResolver(...)` | 이름 매핑 교체. [커스텀 리졸버](#커스텀-테이블컬럼-이름-리졸버) 참고 |
| `CrudHelper.SetLogger(ILogger)` | 생성된 SQL 추적. [로깅](#로깅) 참고 |
| `CrudHelper.ClearCache()` | 캐시된 SQL과 이름을 비움 (위 설정 메서드들은 스스로 호출함) |

## 기본 규칙

- **테이블명** – 클래스명. `[Table("Name")]`으로 변경, `[Table("Name", Schema = "dbo")]`로 스키마 지정.
- **컬럼명** – 속성명. `[Column("Name")]`으로 변경. where 객체의 속성명도 `[Column]`을 거쳐 매핑됩니다.
- **기본 키** – `[Key]` 또는 `[ExplicitKey]`가 붙은 모든 속성. 없으면 이름이 `Id`인 속성(대소문자 무시). 키 속성이 여러 개면 복합 키.
- **컬럼 대상** – 단순 타입 속성 전부(기본형, `string`, `decimal`, `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `byte[]`, .NET 6 이상에서는 `DateOnly`/`TimeOnly`, enum과 그 nullable), `IConvertible` 구현 타입, `[Key]`/`[Column]`이 붙은 속성, `[Editable(true)]`로 명시한 속성. 그 밖의 복합 타입(리스트, 탐색 속성)은 제외됩니다.
- **Insert**는 `[Key]`를 제외합니다. 단 `[Required]`가 붙었거나 타입이 `Guid`/`string`이면 포함하고, `[ExplicitKey]`는 항상 포함합니다. 비어 있는 `Guid` 키는 삽입 전에 순차 GUID로 채워집니다. 정수 키가 INSERT에 포함되지 않으면 엔티티가 어떤 값을 갖고 있든 DB가 생성한 identity 값을 읽어 반환하고, 키가 INSERT에 포함되면 엔티티의 값을 그대로 반환합니다.
- **Update**는 키, `[ReadOnly(true)]`, `[IgnoreUpdate]`, `[NotMapped]`, `[Editable(false)]` 속성을 제외하고 키로 행을 찾습니다.
- where 객체의 **null 값**은 `column is null`이 됩니다.

## 어트리뷰트

`Dapper.MoCrud.Attributes`가 아래 어트리뷰트를 제공합니다. 이름으로 매칭하므로 `System.ComponentModel.DataAnnotations`(`[Key]`, `[Required]`, `[Editable]`), `System.ComponentModel.DataAnnotations.Schema`(`[Table]`, `[Column]`, `[NotMapped]`), `System.ComponentModel`(`[ReadOnly]`)의 동명 어트리뷰트도 그대로 동작합니다.

| 어트리뷰트 | 대상 | 효과 |
| ---------- | ---- | ---- |
| `[Table("name", Schema = "schema")]` | 클래스 | 테이블(및 스키마) 이름 |
| `[Column("name")]` | 속성 | 컬럼명. select에서 속성명으로 별칭 처리됨 |
| `[Key]` | 속성 | 기본 키. `[Required]`가 없고 타입이 `Guid`/`string`이 아니면 insert에서 제외 |
| `[Required]` | 속성 | `[Key]`와 함께 쓰면 직접 지정한 키 값을 insert에 포함 (identity 아님) |
| `[Editable(false)]` | 속성 | select/insert/update 모두 제외 (계산 속성) |
| `[Editable(true)]` | 속성 | 복합 타입 속성을 강제로 SQL에 포함 |
| `[ReadOnly(true)]` | 속성 | select에는 포함, insert/update에서는 제외 (DB 기본값이 있는 `CreatedDate` 등) |
| `[IgnoreSelect]` | 속성 | select 제외 |
| `[IgnoreInsert]` | 속성 | insert 제외 |
| `[IgnoreUpdate]` | 속성 | update 제외 |
| `[NotMapped]` | 속성 | 모든 SQL에서 제외 |
| `[ExplicitKey]` | 속성 | 값을 직접 지정하는 기본 키. 항상 insert에 포함되고, 조회 기준이 되며, update에서는 갱신되지 않음. `[Key]` + `[Required]`와 동일 |

## 예제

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
    public DateTime CreatedDate { get; set; }          // 조회만, 쓰기 안 함

    [Editable(false)]
    public string FullName => FirstName + " " + LastName;   // 컬럼 아님
    public List<User> Friends { get; set; }                  // 복합 타입, 무시됨
}
```

### Get

```csharp
var user = connection.Get<User>(1);
// Select [Id],[strFirstName] as [FirstName],[LastName],[Age],[ScheduledDayOff],[CreatedDate] from [Users] where [Id] = @Id

var first = connection.Get<User>("where [LastName] = @LastName order by [Age]", new { LastName = "Smith" });
```

문자열 인자는 문자열 기본 키라도 항상 `Get<T>(string)` 오버로드로 갑니다. 그래서 SQL 절 키워드(`where`, `order by`, `join` 등)로 시작하지 않는 문자열은 키 값으로 간주해 파라미터로 조회하고, SQL에 이어 붙이지 않습니다.

```csharp
public class City { [Key] public string Name { get; set; } public int Population { get; set; } }

var city = connection.Get<City>("Morgantown");     // Select ... from [City] where [Name] = @Name
```

복합 키는 익명 객체로 넘깁니다.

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

int count      = connection.RecordCount<User>();                                   // 전체 행 수
int adults     = connection.RecordCount<User>("where [Age] >= @Age", new { Age = 18 });
int tensCount  = connection.RecordCount<User>(new { Age = 10 });
```

`string conditions` 오버로드는 입력한 문자열을 생성된 select 뒤에 그대로 붙입니다. 값은 파라미터로 넘기고, 사용자 입력을 절에 이어 붙이지 마세요.

### GetListPaged

```csharp
var page = connection.GetListPaged<User>(2, 10, "where [Age] > @Age", "[LastName] desc", new { Age = 20 });
```

`pageNumber`는 1부터 시작합니다. `orderby`를 비우면 첫 번째 키 컬럼이 쓰이며, `conditions`와 마찬가지로 원시 SQL입니다. 페이징 구문은 dialect에 따라 다릅니다: SQL Server는 `ROW_NUMBER()`, SQL Server 2012는 `OFFSET ... FETCH`, PostgreSQL·SQLite·MySQL은 `LIMIT/OFFSET`, Oracle은 `ROWNUM`, DB2는 `row_number() over`.

### Insert

```csharp
int? id   = connection.Insert(new User { FirstName = "Ann", LastName = "Lee", Age = 30 });
// insert into [Users] ([strFirstName], [LastName], [Age], [ScheduledDayOff]) values (@FirstName, @LastName, @Age, @ScheduledDayOff);
// SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS [id]

long bigId = connection.Insert<long, BigCar>(new BigCar { Make = "Big", Model = "Car" });
Guid guid  = connection.Insert<Guid, GuidEntity>(new GuidEntity { Name = "x" });   // Guid.Empty이면 자동 생성
string key = connection.Insert<string, City>(new City { Name = "Morgantown", Population = 31000 });
```

직접 지정하는 키는 `[ExplicitKey]`를 붙이거나(`[Key]` + `[Required]`도 동일, `Guid`/`string`은 제외) 해야 합니다. 그렇지 않으면 키 컬럼이 insert에서 빠지고 DB가 생성한 identity 값이 반환됩니다.

### Update

```csharp
user.Age = 31;
connection.Update(user);
// update [Users] set [strFirstName] = @FirstName, [LastName] = @LastName, [Age] = @Age, [ScheduledDayOff] = @ScheduledDayOff where [Id] = @Id

connection.Update(user, new[] { "Age" });
// update [Users] set [Age] = @Age where [Id] = @Id
```

`properties` 목록은 속성명과 대소문자를 구분해 비교하며, 없는 이름은 무시됩니다.

### Delete와 DeleteList

```csharp
connection.Delete(user);                       // delete from [Users] where [Id] = @Id
connection.Delete<User>(1);
connection.DeleteList<User>(new { Age = 10 });                              // Delete from [Users] where [Age] = @Age
connection.DeleteList<User>("where [Age] < @Age", new { Age = 18 });
```

`DeleteList`는 필터 없이는 실행되지 않습니다. 속성이 없는 익명 객체(또는 `null`)는 `ArgumentException`을 던지고, 문자열 오버로드는 절이 `where`로 시작해야 합니다. 전체 삭제가 필요하면 `DeleteList<User>("where 1 = 1")`처럼 명시하세요.

### 비동기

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

### 인터페이스와 기반 클래스

쓰기 메서드는 인터페이스나 기반 클래스 타입 변수로도 엔티티를 받습니다.

- **인터페이스**로 넘기면 엔티티의 런타임 타입 기준으로 SQL을 만듭니다.
- **기반 클래스**(또는 더 좁은 타입)로 넘기면 컬럼은 정적 타입에서, 테이블과 키는 런타임 타입에서 가져옵니다. 예를 들어 `Insert<int?, UserSettings>(user)`는 `UserSettings`가 선언한 컬럼만 삽입합니다. 부분 삽입/갱신에 유용합니다.

```csharp
INameColumn entity = new UserWithName { ... };
connection.Insert(entity);
connection.Update(entity, new[] { "Name" });
connection.Delete(entity);
```

## 데이터베이스 dialect

```csharp
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);       // 기본값. ROW_NUMBER 페이징
CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer2012);   // OFFSET ... FETCH 페이징
CrudHelper.SetDialect(CrudHelper.Dialect.PostgreSQL);
CrudHelper.SetDialect(CrudHelper.Dialect.SQLite);
CrudHelper.SetDialect(CrudHelper.Dialect.MySQL);
CrudHelper.SetDialect(CrudHelper.Dialect.Oracle);
CrudHelper.SetDialect(CrudHelper.Dialect.DB2);
```

| Dialect | 식별자 인용 | 파라미터 접두사 | identity 값 조회 |
| ------- | ----------- | --------------- | ---------------- |
| SQLServer, SQLServer2012 | `[name]` | `@` | `SCOPE_IDENTITY()` |
| PostgreSQL | `"name"` (대소문자 보존) | `@` | `LASTVAL()` |
| SQLite | `"name"` | `@` | `LAST_INSERT_ROWID()` |
| MySQL | `` `name` `` | `@` | `LAST_INSERT_ID()` |
| Oracle | `"name"` (대소문자 보존) | `:` | 없음 – 키를 직접 지정해야 함 |
| DB2 | 인용 안 함 | `@` | `IDENTITY_VAL_LOCAL()` |

dialect는 프로세스 전역 정적 상태입니다. 첫 쿼리 전에 시작 시 한 번만 설정하세요. dialect나 리졸버를 바꾸면 SQL 캐시가 비워지지만, 다른 스레드가 쿼리를 실행하는 도중에 바꾸는 것은 안전하지 않습니다.

## 커스텀 테이블/컬럼 이름 리졸버

`CrudHelper.ITableNameResolver`와 `CrudHelper.IColumnNameResolver`를 구현하거나, 기본 구현인 `CrudHelper.TableNameResolver` / `CrudHelper.ColumnNameResolver`를 상속하세요. 리졸버는 SQL에 그대로 들어갈 식별자를 반환하므로 필요하면 `CrudHelper.Encapsulate`로 인용합니다.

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

리졸버가 돌려준 컬럼명이 속성명과 다르면 생성되는 select가 자동으로 속성명 별칭을 붙입니다(`colstringstrangeword as [StrangeWord]`). 따라서 추가 설정 없이 결과가 매핑됩니다.

## 로깅

```csharp
CrudHelper.SetLogger(loggerFactory.CreateLogger("Dapper.MoCrud"));
```

생성되는 모든 SQL이 `Trace` 레벨로 기록됩니다. 디버거가 붙어 있으면 `System.Diagnostics.Trace`에도 출력됩니다.

## 모델 제너레이터

`Dapper.MoCRUD.ModelGenerator`에는 SQL Server 스키마를 읽어 테이블마다 `[Table]`, `[Key]`, `[Column]` 어트리뷰트가 붙은 클래스를 만들어 주는 T4 템플릿(`ModelGenerator.tt.pp`)이 있습니다. SQL Server 전용이며 원본 프로젝트의 것을 그대로 유지하고 있습니다.

## 테스트

`Dapper.MoCRUDTests`는 콘솔 러너입니다(`net8.0`, `net472`). 기본으로 SQLite 데이터베이스를 만들어 모든 테스트를 실행하며, SQL Server·PostgreSQL·MySQL·DB2 실행은 서버가 필요해 `Program.cs`에서 주석 처리되어 있습니다.

```sh
dotnet run --project Dapper.MoCRUDTests -c Release -f net8.0
```

## 라이선스

Apache-2.0 – [License.txt](License.txt) 참고. 원본 Dapper.SimpleCRUD의 저작권은 Eric Coffman에게 있습니다.
