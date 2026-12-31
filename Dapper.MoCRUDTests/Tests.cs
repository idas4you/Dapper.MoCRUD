using System.Data;
using Microsoft.Data.SqlClient;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Data.SQLite;
using MySql.Data.MySqlClient;
using Npgsql;
using IBM.Data.DB2.Core;
using Dapper.MoCrud;
using Dapper.MoCrud.Attributes;

namespace Dapper.MoCRUDTests
{
    #region DTOClasses
    [Table("Users")]
    public class UserEditableSettings
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
    }

    [Table("Users")]
    public class User : UserEditableSettings
    {
        //we modified so enums were automatically handled, we should also automatically handle nullable enums
        public DayOfWeek? ScheduledDayOff { get; set; }

        [ReadOnly(true)]
        public DateTime CreatedDate { get; set; }

        [NotMapped]
        public int NotMappedInt { get; set; }
    }

    [Table("Users")]
    public class User1
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
        public int? ScheduledDayOff { get; set; }
    }

    public class Car
    {
        #region DatabaseFields
        //System.ComponentModel.DataAnnotations.Key
        [Key]
        public int CarId { get; set; }
        public int? Id { get; set; }
        public string Make { get; set; }
        public string Model { get; set; }
        #endregion

        #region RelatedTables
        public List<User> Users { get; set; }
        #endregion

        #region AdditionalFields
        [Editable(false)]
        public string MakeWithModel { get { return Make + " (" + Model + ")"; } }
        #endregion

    }

    public class BigCar
    {
        #region DatabaseFields
        //System.ComponentModel.DataAnnotations.Key
        [Key]
        public long CarId { get; set; }
        public string Make { get; set; }
        public string Model { get; set; }
        #endregion

    }

    [Table("CarLog", Schema = "Log")]
    public class CarLog
    {
        public int Id { get; set; }
        public string LogNotes { get; set; }
    }

    /// <summary>
    /// This class should be used for failing tests, since no schema is specified and 'CarLog' is not on dbo
    /// </summary>
    [Table("CarLog")]
    public class SchemalessCarLog
    {
        public int Id { get; set; }
        public string LogNotes { get; set; }
    }

    public class City
    {
        [Key]
        public string Name { get; set; }
        public int Population { get; set; }
    }

    public interface INameColumn
    {
        string Name { get; set; }
    }

    [Table("City")]
    public class CityWithIName : City, INameColumn
    {

    }

    [Table("Users")]
    public class UserWithIName : User, INameColumn
    {

    }

    public class GUIDTest
    {
        [Key]
        public Guid Id { get; set; }
        public string Name { get; set; }
    }

    public class StringTest
    {
        [Key]
        public string stringkey { get; set; }
        public string name { get; set; }
    }

    public class StrangeColumnNames
    {
        [Key]
        [Column("ItemId")]
        public int Id { get; set; }
        public string Word { get; set; }
        [Column("colstringstrangeword")]
        public string StrangeWord { get; set; }
        [Column("KeywordedProperty")]
        public string Select { get; set; }
        [Editable(false)]
        public string ExtraProperty { get; set; }
    }

    public class IgnoreColumns
    {
        [Key]
        public int Id { get; set; }
        [IgnoreInsert]
        public string IgnoreInsert { get; set; }
        [IgnoreUpdate]
        public string IgnoreUpdate { get; set; }
        [IgnoreSelect]
        public string IgnoreSelect { get; set; }
        [IgnoreInsert]
        [IgnoreUpdate]
        [IgnoreSelect]
        public string IgnoreAll { get; set; }
    }

    public class UserWithoutAutoIdentity
    {
        [Key]
        [Required]
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
    }

    [Table("UsersWithOffice")]
    public class UserWithOffice
    {
        [Key]
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
        public OfficeId? Office { get; set; }
    }

    public class KeyMaster
    {
        [Key, Required]
        public int Key1 { get; set; }
        [Key, Required]
        public int Key2 { get; set; }
    }

    //a key assigned by the caller: inserted as given, used for lookups, never part of an update's SET
    [Table("UserWithoutAutoIdentity")]
    public class UserWithExplicitKey
    {
        [ExplicitKey]
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
    }

    //maps onto StrangeColumnNames through a resolver instead of [Column] attributes
    [Table("StrangeColumnNames")]
    public class StrangeViaResolver
    {
        [Key]
        public int ItemId { get; set; }
        public string Word { get; set; }
        public string StrangeWord { get; set; }
        public string KeywordedProperty { get; set; }
    }

    public class StrangeColumnResolver : CrudHelper.ColumnNameResolver
    {
        public override string ResolveColumnName(System.Reflection.PropertyInfo propertyInfo)
        {
            //StrangeWord lives in the colstringstrangeword column; everything else keeps its name
            return propertyInfo.Name == "StrangeWord" ? CrudHelper.Encapsulate("colstringstrangeword") : base.ResolveColumnName(propertyInfo);
        }
    }

#if NET6_0_OR_GREATER
    public class WithDateOnly
    {
        public int Id { get; set; }
        public DateOnly Day { get; set; }
        public TimeOnly? Time { get; set; }
    }
#endif

    //two entities mapped to different tables behind one base class, to exercise calls made through the base type
    public abstract class PersonBase
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
    }

    [Table("Users")]
    public class PersonInUsers : PersonBase
    {
    }

    [Table("UserWithoutAutoIdentity")]
    public class PersonWithoutIdentity : PersonBase
    {
    }

    //keyed by a nullable column, so that the key itself can be null
    [Table("Users")]
    public class UserKeyedByDayOff
    {
        [Key]
        public int? ScheduledDayOff { get; set; }
        public string Name { get; set; }
        public int Age { get; set; }
    }

    //collects the SQL that CrudHelper traces through SetLogger
    public class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Lines { get; } = new List<string>();
        public IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            Lines.Add(formatter(state, exception));
        }
    }

    #endregion

    public class Tests
    {
        public Tests(CrudHelper.Dialect dbtype)
        {
            _dbtype = dbtype;
        }
        private CrudHelper.Dialect _dbtype;

        private IDbConnection GetOpenConnection()
        {

            IDbConnection connection;
            if (_dbtype == CrudHelper.Dialect.PostgreSQL)
            {
                connection = new NpgsqlConnection(String.Format("Server={0};Port={1};User Id={2};Password={3};Database={4};", "localhost", "5432", "postgres", "postgrespass", "testdb"));
                CrudHelper.SetDialect(CrudHelper.Dialect.PostgreSQL);
            }
            else if (_dbtype == CrudHelper.Dialect.SQLite)
            {
                connection = new SQLiteConnection("Data Source=MyDatabase.sqlite;Version=3;");
                CrudHelper.SetDialect(CrudHelper.Dialect.SQLite);
            }
            else if (_dbtype == CrudHelper.Dialect.MySQL)
            {
                connection = new MySqlConnection(String.Format("Server={0};Port={1};User Id={2};Password={3};Database={4};", "localhost", "3306", "root", "admin", "testdb"));
                CrudHelper.SetDialect(CrudHelper.Dialect.MySQL);
            }
            else if (_dbtype == CrudHelper.Dialect.DB2)
            {
                connection = new DB2Connection(string.Format("Server={0};UID={1};PWD={2};Database={3};", "localhost:50000", "db2admin", "db2admin", "testdb"));
                CrudHelper.SetDialect(CrudHelper.Dialect.DB2);
            }
            else
            {
                connection = new SqlConnection($@"Data Source={Program.SQLServerName};Initial Catalog=DappermoCRUDTestDb;Integrated Security=True;MultipleActiveResultSets=true;TrustServerCertificate=True;");
                CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);
            }

            connection.Open();
            return connection;
        }

        //basic tests
        public void TestInsertWithSpecifiedTableName()
        {
            using (var connection = GetOpenConnection())
            {

                var id = connection.Insert(new User { Name = "TestInsertWithSpecifiedTableName", Age = 10 });
                var user = connection.Get<User>(id);
                user.Name.IsEqualTo("TestInsertWithSpecifiedTableName");
                connection.Delete<User>(id);

            }
        }

        public void TestMassInsert()
        {
            //With cached strinb builder, this tests runs 2.5X faster (From 400ms to 180ms)
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                for (int i = 0; i < 1000; i++)
                {
                    var id = connection.Insert(new User { Name = $"Name #{i}", Age = i }, transaction);
                }
            }
        }

        public void TestMassUpdate() //356
        {
            //With cached strinb builder, this tests runs 2.5X faster (From 375ms to 140ms)
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                var id = connection.Insert(new User { Name = "New User", Age = 0 }, transaction);
                var user = connection.Get<User>(id, transaction);

                for (int i = 1; i <= 1000; i++)
                {
                    user.Age = i;
                    connection.Update(user, new List<string> { nameof(User.Age)}, transaction);
                }
            }
        }

        public void TestInsertUsingBigIntPrimaryKey()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert<long, BigCar>(new BigCar { Make = "Big", Model = "Car" });
                (id > 2147483649).IsTrue();
                connection.Get<BigCar>(id).Make.IsEqualTo("Big");
                connection.Delete<BigCar>(id).IsEqualTo(1);
            }
        }

        public void TestInsertUsingOtherIntegralKeyTypes()
        {
            using (var connection = GetOpenConnection())
            {
                //the identity is read back for every integral key type, not only int and long
                short shortId = connection.Insert<short, User>(new User { Name = "short", Age = 1 });
                (shortId > 0).IsTrue();
                uint uintId = connection.Insert<uint, User>(new User { Name = "uint", Age = 1 });
                (uintId > (uint)shortId).IsTrue();
                ushort ushortId = connection.Insert<ushort, User>(new User { Name = "ushort", Age = 1 });
                (ushortId > uintId).IsTrue();
                connection.Get<User>(ushortId).Name.IsEqualTo("ushort");
                connection.Execute("Delete from Users");
            }
        }

        public async Task TestInsertAfterDeleteReturnsNewIdentity()
        {
            using (var connection = GetOpenConnection())
            {
                //the entity keeps its old Id after the delete; a key that is not inserted must still come from the database
                var user = new User { Name = "Reinserted", Age = 1 };
                var firstId = connection.Insert(user).Value;
                user.Id = firstId;
                connection.Delete(user).IsEqualTo(1);

                var secondId = connection.Insert(user).Value;
                (secondId != firstId).IsTrue();
                connection.Get<User>(secondId).Name.IsEqualTo("Reinserted");

                var thirdId = (await connection.InsertAsync(user)).Value;
                (thirdId != secondId).IsTrue();
                connection.RecordCount<User>(new { Name = "Reinserted" }).IsEqualTo(2);
                connection.Execute("Delete from Users");
            }
        }

        public void TestInsertUsingGenericLimitedFields()
        {
            using (var connection = GetOpenConnection())
            {
                //arrange
                var user = new User { Name = "User1", Age = 10, ScheduledDayOff = DayOfWeek.Friday };

                //act
                var id = connection.Insert<int?, UserEditableSettings>(user);

                //assert
                var insertedUser = connection.Get<User>(id);
                insertedUser.ScheduledDayOff.IsNull();

                connection.Delete<User>(id);
            }
        }

        public void TestSimpleGet()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "UserTestSimpleGet", Age = 10 });
                var user = connection.Get<User>(id);
                user.Name.IsEqualTo("UserTestSimpleGet");
                connection.Delete<User>(id);

            }
        }

        public void TestDeleteById()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "UserTestDeleteById", Age = 10 });
                connection.Delete<User>(id);
                connection.Get<User>(id).IsNull();
            }
        }

        public void TestDeleteByObject()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestDeleteByObject", Age = 10 });
                var user = connection.Get<User>(id);
                connection.Delete(user);
                connection.Get<User>(id).IsNull();
            }
        }

        public void TestSimpleGetList()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestSimpleGetList1", Age = 10 });
                connection.Insert(new User { Name = "TestSimpleGetList2", Age = 10 });
                var user = connection.GetList<User>(new { });
                user.Count().IsEqualTo(2);
                connection.Execute("Delete from Users");
            }
        }

        public void TestFilteredGetList()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestFilteredGetList1", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetList2", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetList3", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetList4", Age = 11 });

                var user = connection.GetList<User>(new { Age = 10 });
                user.Count().IsEqualTo(3);
                connection.Execute("Delete from Users");
            }
        }


        public void TestFilteredGetListWithMultipleKeys()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new KeyMaster { Key1 = 1, Key2 = 1 });
                connection.Insert(new KeyMaster { Key1 = 1, Key2 = 2 });
                connection.Insert(new KeyMaster { Key1 = 1, Key2 = 3 });
                connection.Insert(new KeyMaster { Key1 = 2, Key2 = 4 });

                var keyMasters = connection.GetList<KeyMaster>(new { Key1 = 1 });
                keyMasters.Count().IsEqualTo(3);
                connection.Execute("Delete from KeyMaster");
            }
        }


        public void TestFilteredWithSQLGetList()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestFilteredWithSQLGetList1", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredWithSQLGetList2", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredWithSQLGetList3", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredWithSQLGetList4", Age = 11 });

                var user = connection.GetList<User>("where Name like 'TestFilteredWithSQLGetList%' and Age = 10");
                user.Count().IsEqualTo(3);
                connection.Execute("Delete from Users");
            }
        }

        public void TestGetListWithNullWhere()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestGetListWithNullWhere", Age = 10 });
                var user = connection.GetList<User>(null);
                user.Count().IsEqualTo(1);
                connection.Execute("Delete from Users");
            }
        }

        public void TestGetListWithoutWhere()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestGetListWithoutWhere", Age = 10 });
                var user = connection.GetAll<User>();
                user.Count().IsEqualTo(1);
                connection.Execute("Delete from Users");
            }
        }

        public void TestsGetListWithParameters()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestsGetListWithParameters1", Age = 10 });
                connection.Insert(new User { Name = "TestsGetListWithParameters2", Age = 10 });
                connection.Insert(new User { Name = "TestsGetListWithParameters3", Age = 10 });
                connection.Insert(new User { Name = "TestsGetListWithParameters4", Age = 11 });

                var user = connection.GetList<User>("where Age > @Age", new { Age = 10 });
                user.Count().IsEqualTo(1);
                connection.Execute("Delete from Users");
            }
        }

        public void Tests_Insert_GetList_WithOfficeId()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId1", Office = null });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId2", Office = new OfficeId(123) });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId3", Office = new OfficeId(123) });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId4", Office = new OfficeId(456) });

                var users = connection.GetList<UserWithOffice>(new { Office = new OfficeId(123) }).ToList();
                users.Count.IsEqualTo(2);

                users[0].Office.HasValue.IsTrue();
                users[0].Office.Value.Id.IsEqualTo(123);

                connection.Execute("Delete from UsersWithOffice");
            }
        }

        public void Tests_Update_Get_WithOfficeId()
        {
            int user1Id = 0;
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId1", Office = null });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId2", Office = new OfficeId(123) });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId3", Office = new OfficeId(123) });
                connection.Insert(new UserWithOffice { Name = "TestsGetListWithOfficeId4", Office = new OfficeId(456) });

                var userCount = connection.RecordCount<UserWithOffice>();
                userCount.IsEqualTo(4);

                var user1 = connection.GetList<UserWithOffice>(new { Name = "TestsGetListWithOfficeId1" }).FirstOrDefault();
                user1.Name.IsEqualTo("TestsGetListWithOfficeId1");
                user1.Office.IsNull();
                user1Id = user1.Id;

                user1.Office = new OfficeId(999);
                connection.Update(user1);
            }

            using (var connection = GetOpenConnection())
            {
                var user1again = connection.Get<UserWithOffice>(user1Id);
                user1again.Name.IsEqualTo("TestsGetListWithOfficeId1");
                user1again.Office.HasValue.IsTrue();
                user1again.Office.Value.Id.IsEqualTo(999);

                connection.Execute("Delete from UsersWithOffice");
            }
        }

        public void TestGetWithReadonlyProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestGetWithReadonlyProperty", Age = 10 });
                var user = connection.Get<User>(id);
                user.CreatedDate.Year.IsEqualTo(DateTime.Now.Year);
                connection.Execute("Delete from Users");
            }
        }

        public void TestInsertWithReadonlyProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestInsertWithReadonlyProperty", Age = 10, CreatedDate = new DateTime(2001, 1, 1) });
                var user = connection.Get<User>(id);
                //the date can't be 2001 - it should be the autogenerated date from the database
                user.CreatedDate.Year.IsEqualTo(DateTime.Now.Year);
                connection.Execute("Delete from Users");
            }
        }

        public void TestUpdateWithReadonlyProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestUpdateWithReadonlyProperty", Age = 10 });
                var user = connection.Get<User>(id);
                user.Age = 11;
                user.CreatedDate = new DateTime(2001, 1, 1);
                connection.Update(user);
                user = connection.Get<User>(id);
                //don't allow changing created date since it has a readonly attribute
                user.CreatedDate.Year.IsEqualTo(DateTime.Now.Year);
                connection.Execute("Delete from Users");
            }
        }

        public void TestGetWithNotMappedProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestGetWithNotMappedProperty", Age = 10, NotMappedInt = 1000 });
                var user = connection.Get<User>(id);
                user.NotMappedInt.IsEqualTo(0);
                connection.Execute("Delete from Users");
            }
        }

        public void TestInsertWithNotMappedProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestInsertWithNotMappedProperty", Age = 10, CreatedDate = new DateTime(2001, 1, 1), NotMappedInt = 1000 });
                var user = connection.Get<User>(id);
                user.NotMappedInt.IsEqualTo(0);
                connection.Execute("Delete from Users");
            }
        }

        public void TestUpdateWithNotMappedProperty()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestUpdateWithNotMappedProperty", Age = 10 });
                var user = connection.Get<User>(id);
                user.Age = 11;
                user.CreatedDate = new DateTime(2001, 1, 1);
                user.NotMappedInt = 1234;
                connection.Update(user);
                user = connection.Get<User>(id);

                user.NotMappedInt.IsEqualTo(0);

                connection.Execute("Delete from Users");
            }
        }

        public void TestInsertWithSpecifiedKey()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new Car { Make = "Honda", Model = "Civic" });
                id.IsEqualTo(1);
            }
        }

        public void TestInsertWithExtraPropertiesShouldSkipNonSimpleTypesAndPropertiesMarkedEditableFalse()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new Car { Make = "Honda", Model = "Civic", Users = new List<User> { new User { Age = 12, Name = "test" } } });
                id.IsEqualTo(2);
            }
        }

        public void TestUpdate()
        {
            using (var connection = GetOpenConnection())
            {
                var newid = (int)connection.Insert(new Car { Make = "Honda", Model = "Civic" });
                var newitem = connection.Get<Car>(newid);
                newitem.Make = "Toyota";
                connection.Update(newitem);
                var updateditem = connection.Get<Car>(newid);
                updateditem.Make.IsEqualTo("Toyota");
                connection.Delete<Car>(newid);
            }
        }

        /// <summary>
        /// We expect scheduled day off to NOT be updated, since it's not a property of UserEditableSettings
        /// </summary>
        public void TestUpdateUsingGenericLimitedFields()
        {
            using (var connection = GetOpenConnection())
            {
                //arrange
                var user = new User { Name = "User1", Age = 10, ScheduledDayOff = DayOfWeek.Friday };
                user.Id = connection.Insert(user) ?? 0;

                user.ScheduledDayOff = DayOfWeek.Thursday;
                var userAsEditableSettings = (UserEditableSettings)user;
                userAsEditableSettings.Name = "User++";

                connection.Update(userAsEditableSettings);

                //act
                var insertedUser = connection.Get<User>(user.Id);

                //assert
                insertedUser.Name.IsEqualTo("User++");
                insertedUser.ScheduledDayOff.IsEqualTo(DayOfWeek.Friday);

                connection.Delete<User>(user.Id);
            }
        }

        public void TestDeleteByObjectWithAttributes()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new Car { Make = "Honda", Model = "Civic" });
                var car = connection.Get<Car>(id);
                connection.Delete(car);
                connection.Get<Car>(id).IsNull();
            }
        }

        public void TestDeleteByMultipleKeyObjectWithAttributes()
        {
            using (var connection = GetOpenConnection())
            {
                var keyMaster = new KeyMaster { Key1 = 1, Key2 = 2 };
                connection.Insert(keyMaster);
                var car = connection.Get<KeyMaster>(new { Key1 = 1, Key2 = 2 });
                connection.Delete(car);
                connection.Get<KeyMaster>(keyMaster).IsNull();
            }
        }

        public void TestComplexTypesMarkedEditableAreSaved()
        {
            using (var connection = GetOpenConnection())
            {
                var id = (int)connection.Insert(new User { Name = "User", Age = 11, ScheduledDayOff = DayOfWeek.Friday });
                var user1 = connection.Get<User>(id);
                user1.ScheduledDayOff.IsEqualTo(DayOfWeek.Friday);
                connection.Delete(user1);
            }
        }

        public void TestNullableSimpleTypesAreSaved()
        {
            using (var connection = GetOpenConnection())
            {
                var id = (int)connection.Insert(new User1 { Name = "User", Age = 11, ScheduledDayOff = 2 });
                var user1 = connection.Get<User1>(id);
                user1.ScheduledDayOff.IsEqualTo(2);
                connection.Delete(user1);
            }
        }

        public void TestInsertIntoDifferentSchema()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new CarLog { LogNotes = "blah blah blah" });
                id.IsEqualTo(1);
                connection.Delete<CarLog>(id);

            }
        }

        public void TestGetFromDifferentSchema()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new CarLog { LogNotes = "TestGetFromDifferentSchema" });
                var carlog = connection.Get<CarLog>(id);
                carlog.LogNotes.IsEqualTo("TestGetFromDifferentSchema");
                connection.Delete<CarLog>(id);
            }
        }

        public void TestTryingToGetFromTableInSchemaWithoutDataAnnotationShouldFail()
        {
            using (var connection = GetOpenConnection())
            {
                try
                {
                    connection.Get<SchemalessCarLog>(1);
                }
                catch (Exception)
                {
                    //we expect to get an exception, so return
                    return;
                }

                //if we get here without throwing an exception, the test failed.
                throw new ApplicationException("Expected exception");
            }
        }

        public void TestGetFromTableWithNonIntPrimaryKey()
        {
            using (var connection = GetOpenConnection())
            {
                //note - there's not support for inserts without a non-int id, so drop down to a normal execute
                //insert a second row first so that an unfiltered query would return the wrong city
                connection.Execute("INSERT INTO CITY (NAME, POPULATION) VALUES ('Fairmont', 18737)");
                connection.Execute("INSERT INTO CITY (NAME, POPULATION) VALUES ('Morgantown', 31000)");
                var city = connection.Get<City>("Morgantown");
                city.Name.IsEqualTo("Morgantown");
                city.Population.IsEqualTo(31000);

                //a key value containing SQL must be treated as a parameter, not concatenated into the query
                var injected = connection.Get<City>("x; delete from City --");
                injected.IsNull();
                connection.RecordCount<City>().IsEqualTo(2);

                //a real SQL clause still works through the conditions path
                var byClause = connection.Get<City>("where Population = @Population", new { Population = 18737 });
                byClause.Name.IsEqualTo("Fairmont");
                connection.DeleteList<City>("where Name in ('Morgantown','Fairmont')");
            }
        }

        public void TestDeleteFromTableWithNonIntPrimaryKey()
        {
            using (var connection = GetOpenConnection())
            {
                //note - there's not support for inserts without a non-int id, so drop down to a normal execute
                connection.Execute("INSERT INTO CITY (NAME, POPULATION) VALUES ('Fairmont', 18737)");
                connection.Delete<City>("Fairmont").IsEqualTo(1);
            }
        }

        public void TestNullableEnumInsert()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "Enum-y", Age = 10, ScheduledDayOff = DayOfWeek.Thursday });
                var user = connection.GetList<User>(new { Name = "Enum-y" }).FirstOrDefault() ?? new User();
                user.ScheduledDayOff.IsEqualTo(DayOfWeek.Thursday);
                connection.Delete<User>(user.Id);
            }
        }

        //dialect test 

        public void TestChangeDialect()
        {
            try
            {
                CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);
                CrudHelper.GetDialect().IsEqualTo(CrudHelper.Dialect.SQLServer.ToString());
                CrudHelper.SetDialect(CrudHelper.Dialect.PostgreSQL);
                CrudHelper.GetDialect().IsEqualTo(CrudHelper.Dialect.PostgreSQL.ToString());
            }
            finally
            {
                //the dialect is process wide, leave it as the suite expects it
                CrudHelper.SetDialect(_dbtype);
            }
        }

        public void TestSetDialectClearsCachedSql()
        {
            //SQLite accepts both [bracket] and "quote" identifiers, so the SQL built for the other dialect still executes
            if (_dbtype != CrudHelper.Dialect.SQLite) return;

            var log = new CapturingLogger();
            CrudHelper.SetLogger(log);
            try
            {
                using (var connection = GetOpenConnection())
                {
                    connection.GetList<User>(new { Age = 1 }).ToList();
                    log.Lines.Last().Contains("\"Users\"").IsTrue();
                    log.Lines.Last().Contains("\"Age\"").IsTrue();

                    //cached table, column and SQL fragments must be rebuilt with the new quoting
                    CrudHelper.SetDialect(CrudHelper.Dialect.SQLServer);
                    log.Lines.Clear();
                    connection.GetList<User>(new { Age = 1 }).ToList();
                    log.Lines.Last().Contains("[Users]").IsTrue();
                    log.Lines.Last().Contains("[Age]").IsTrue();
                }
            }
            finally
            {
                CrudHelper.SetLogger(null);
                CrudHelper.SetDialect(_dbtype);
            }
        }


        //        A GUID is being created and returned on insert but never actually
        //applied to the insert query.

        //This can be seen on a table where the key
        //is a GUID and defaults to (newid()) and no GUID is provided on the
        //insert. Dapper will generate a GUID but it is not applied so the GUID is
        //generated by newid() but the Dapper GUID is returned instead which is
        //incorrect.


        //GUID primary key tests

        public void TestInsertIntoTableWithUnspecifiedGuidKey()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert<Guid, GUIDTest>(new GUIDTest { Name = "GuidUser" });
                id.GetType().Name.IsEqualTo("Guid");
                var record = connection.Get<GUIDTest>(id);
                record.Name.IsEqualTo("GuidUser");
                connection.Delete<GUIDTest>(id);
            }
        }

        public void TestInsertIntoTableWithGuidKey()
        {
            using (var connection = GetOpenConnection())
            {
                var guid = new Guid("1a6fb33d-7141-47a0-b9fa-86a1a1945da9");
                var id = connection.Insert<Guid, GUIDTest>(new GUIDTest { Name = "InsertIntoTableWithGuidKey", Id = guid });
                id.IsEqualTo(guid);
                connection.Delete<GUIDTest>(id);
            }
        }

        public void TestGetRecordWithGuidKey()
        {
            using (var connection = GetOpenConnection())
            {
                var guid = new Guid("2a6fb33d-7141-47a0-b9fa-86a1a1945da9");
                connection.Insert<Guid, GUIDTest>(new GUIDTest { Name = "GetRecordWithGuidKey", Id = guid });
                var id = connection.GetAll<GUIDTest>().First().Id;
                var record = connection.Get<GUIDTest>(id);
                record.Name.IsEqualTo("GetRecordWithGuidKey");
                connection.Delete<GUIDTest>(id);

            }
        }

        public void TestDeleteRecordWithGuidKey()
        {
            using (var connection = GetOpenConnection())
            {
                var guid = new Guid("3a6fb33d-7141-47a0-b9fa-86a1a1945da9");
                connection.Insert<Guid, GUIDTest>(new GUIDTest { Name = "DeleteRecordWithGuidKey", Id = guid });
                var id = connection.GetAll<GUIDTest>().First().Id;
                connection.Delete<GUIDTest>(id);
                connection.Get<GUIDTest>(id).IsNull();
            }
        }
        public void TestInsertIntoTableWithStringKey()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert<string, StringTest>(new StringTest { stringkey = "123xyz", name = "Bob" });
                id.IsEqualTo("123xyz");
                connection.Delete<StringTest>(id);
            }
        }

#if !NET40
        //async  tests
        public void TestMultiInsertASync()
        {
            using (var connection = GetOpenConnection())
            {
                connection.InsertAsync(new User { Name = "TestMultiInsertASync1", Age = 10 });
                connection.InsertAsync(new User { Name = "TestMultiInsertASync2", Age = 10 });
                connection.InsertAsync(new User { Name = "TestMultiInsertASync3", Age = 10 });
                connection.InsertAsync(new User { Name = "TestMultiInsertASync4", Age = 11 });
                System.Threading.Thread.Sleep(300);
                //tiny wait to let the inserts happen
                var list = connection.GetList<User>(new { Age = 10 });
                list.Count().IsEqualTo(3);
                connection.Execute("Delete from Users");

            }
        }

        public async Task MultiInsertWithGuidAsync()
        {
            using (var connection = GetOpenConnection())
            {
                await connection.InsertAsync<Guid, GUIDTest>(new GUIDTest { Name = "MultiInsertWithGuidAsync" });
                await connection.InsertAsync<Guid, GUIDTest>(new GUIDTest { Name = "MultiInsertWithGuidAsync" });
                await connection.InsertAsync<Guid, GUIDTest>(new GUIDTest { Name = "MultiInsertWithGuidAsync" });
                await connection.InsertAsync<Guid, GUIDTest>(new GUIDTest { Name = "MultiInsertWithGuidAsync" });
                //tiny wait to let the inserts happen
                System.Threading.Thread.Sleep(300);
                var list = connection.GetList<GUIDTest>(new { Name = "MultiInsertWithGuidAsync" });
                list.Count().IsEqualTo(4);
                connection.Execute("Delete from GUIDTest");
            }
        }

        public void TestSimpleGetAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestSimpleGetAsync", Age = 10 });
                var user = connection.GetAsync<User>(id);
                user.Result.Name.IsEqualTo("TestSimpleGetAsync");
                connection.Delete<User>(id);
            }
        }

        public void TestMultipleKeyGetAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var keyMaster = new KeyMaster { Key1 = 1, Key2 = 2 };
                connection.Insert(keyMaster);
                var result = connection.GetAsync<KeyMaster>(new { Key1 = 1, Key2 = 2 });
                result.Result.Key1.IsEqualTo(1);
                result.Result.Key2.IsEqualTo(2);
                connection.Delete(keyMaster);
            }
        }

        public async Task TestDeleteByIdAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "UserAsyncDelete", Age = 10 });
                await connection.DeleteAsync<User>(id);
                //tiny wait to let the delete happen
                connection.Get<User>(id).IsNull();
            }
        }

        public void TestDeleteByObjectAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new User { Name = "TestDeleteByObjectAsync", Age = 10 });
                var user = connection.Get<User>(id);
                connection.DeleteAsync(user);
                connection.Get<User>(id).IsNull();
                connection.Delete<User>(id);
            }
        }

        public void TestDeleteByMultipleKeyObject()
        {
            using (var connection = GetOpenConnection())
            {
                var keyMaster = new KeyMaster { Key1 = 1, Key2 = 2 };
                connection.Insert(keyMaster);
                connection.Get<KeyMaster>(keyMaster);
                connection.Delete<KeyMaster>(new { Key1 = 1, Key2 = 2 });
                connection.Get<KeyMaster>(keyMaster).IsNull();
                connection.Delete(keyMaster);
            }
        }

        public void TestSimpleGetListAsync()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestSimpleGetListAsync1", Age = 10 });
                connection.Insert(new User { Name = "TestSimpleGetListAsync2", Age = 10 });
                var user = connection.GetListAsync<User>(new { });
                user.Result.Count().IsEqualTo(2);
                connection.Execute("Delete from Users");
            }
        }

        public void TestFilteredGetListAsync()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestFilteredGetListAsync1", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListAsync2", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListAsync3", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListAsync4", Age = 11 });

                var user = connection.GetListAsync<User>(new { Age = 10 });
                user.Result.Count().IsEqualTo(3);
                connection.Execute("Delete from Users");
            }
        }

        public void TestFilteredGetListParametersAsync()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestFilteredGetListParametersAsync1", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListParametersAsync2", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListParametersAsync3", Age = 10 });
                connection.Insert(new User { Name = "TestFilteredGetListParametersAsync4", Age = 11 });

                var user = connection.GetListAsync<User>("where Age = @Age", new { Age = 10 });
                user.Result.Count().IsEqualTo(3);
                connection.Execute("Delete from Users");
            }
        }

        public void TestRecordCountAsync()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(30);
                connection.RecordCountAsync<User>().Result.IsEqualTo(30);

                connection.RecordCountAsync<User>("where age = 10 or age = 11").Result.IsEqualTo(2);


                connection.Execute("Delete from Users");
            }

        }

        public void TestRecordCountByObjectAsync()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(30);
                connection.RecordCountAsync<User>().Result.IsEqualTo(30);

                connection.RecordCountAsync<User>(new { age = 10 }).Result.IsEqualTo(1);


                connection.Execute("Delete from Users");
            }

        }

        public void TestInsertWithSpecifiedPrimaryKeyAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.InsertAsync(new UserWithoutAutoIdentity() { Id = 999, Name = "User999Async", Age = 10 });
                id.Result.IsEqualTo(999);
                var user = connection.GetAsync<UserWithoutAutoIdentity>(999);
                user.Result.Name.IsEqualTo("User999Async");
                connection.Execute("Delete from UserWithoutAutoIdentity");
            }
        }


        public async Task TestInsertWithMultiplePrimaryKeysAsync()
        {
            using (var connection = GetOpenConnection())
            {
                var keyMaster = new KeyMaster { Key1 = 1, Key2 = 2 };
                await connection.InsertAsync(keyMaster);
                var result = connection.GetAsync<KeyMaster>(new { Key1 = 1, Key2 = 2 });
                result.Result.Key1.IsEqualTo(1);
                result.Result.Key2.IsEqualTo(2);
                connection.Execute("Delete from KeyMaster");
            }
        }
        public void TestInsertUsingGenericLimitedFieldsAsync()
        {
            using (var connection = GetOpenConnection())
            {
                //arrange
                var user = new User { Name = "User1", Age = 10, ScheduledDayOff = DayOfWeek.Friday };

                //act
                var idTask = connection.InsertAsync<int?, UserEditableSettings>(user);
                idTask.Wait();
                var id = idTask.Result;

                //assert
                var insertedUser = connection.Get<User>(id);
                insertedUser.ScheduledDayOff.IsNull();

                connection.Delete<User>(id);
            }
        }

        /// <summary>
        /// We expect scheduled day off to NOT be updated, since it's not a property of UserEditableSettings
        /// </summary>
        public void TestUpdateUsingGenericLimitedFieldsAsync()
        {
            using (var connection = GetOpenConnection())
            {
                //arrange
                var user = new User { Name = "User1", Age = 10, ScheduledDayOff = DayOfWeek.Friday };
                user.Id = connection.Insert(user) ?? 0;

                user.ScheduledDayOff = DayOfWeek.Thursday;
                var userAsEditableSettings = (UserEditableSettings)user;
                userAsEditableSettings.Name = "User++";

                connection.UpdateAsync(userAsEditableSettings).Wait();

                //act
                var insertedUser = connection.Get<User>(user.Id);

                //assert
                insertedUser.Name.IsEqualTo("User++");
                insertedUser.ScheduledDayOff.IsEqualTo(DayOfWeek.Friday);

                connection.Delete<User>(user.Id);
            }
        }
#endif
        //column attribute tests

        public void TestInsertWithSpecifiedColumnName()
        {
            using (var connection = GetOpenConnection())
            {
                var itemId = connection.Insert(new StrangeColumnNames { Word = "InsertWithSpecifiedColumnName", StrangeWord = "Strange 1" });
                itemId.IsEqualTo(1);
                connection.Delete<StrangeColumnNames>(itemId);

            }
        }

        public void TestDeleteByObjectWithSpecifiedColumnName()
        {
            using (var connection = GetOpenConnection())
            {
                var itemId = connection.Insert(new StrangeColumnNames { Word = "TestDeleteByObjectWithSpecifiedColumnName", StrangeWord = "Strange 1" });
                var strange = connection.Get<StrangeColumnNames>(itemId);
                connection.Delete(strange);
                connection.Get<StrangeColumnNames>(itemId).IsNull();
            }
        }

        public void TestSimpleGetListWithSpecifiedColumnName()
        {
            using (var connection = GetOpenConnection())
            {
                var id1 = connection.Insert(new StrangeColumnNames { Word = "TestSimpleGetListWithSpecifiedColumnName1", StrangeWord = "Strange 2", });
                var id2 = connection.Insert(new StrangeColumnNames { Word = "TestSimpleGetListWithSpecifiedColumnName2", StrangeWord = "Strange 3", });
                var strange = connection.GetList<StrangeColumnNames>(new { });
                strange.First().StrangeWord.IsEqualTo("Strange 2");
                strange.Count().IsEqualTo(2);
                connection.Delete<StrangeColumnNames>(id1);
                connection.Delete<StrangeColumnNames>(id2);
            }
        }

        public void TestUpdateWithSpecifiedColumnName()
        {
            using (var connection = GetOpenConnection())
            {
                var newid = (int)connection.Insert(new StrangeColumnNames { Word = "Word Insert", StrangeWord = "Strange Insert" });
                var newitem = connection.Get<StrangeColumnNames>(newid);
                newitem.Word = "Word Update";
                connection.Update(newitem);
                var updateditem = connection.Get<StrangeColumnNames>(newid);
                updateditem.Word.IsEqualTo("Word Update");
                connection.Delete<StrangeColumnNames>(newid);
            }
        }

        public void TestFilteredGetListWithSpecifiedColumnName()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new StrangeColumnNames { Word = "Word 5", StrangeWord = "Strange 1", });
                connection.Insert(new StrangeColumnNames { Word = "Word 6", StrangeWord = "Strange 2", });
                connection.Insert(new StrangeColumnNames { Word = "Word 7", StrangeWord = "Strange 2", });
                connection.Insert(new StrangeColumnNames { Word = "Word 8", StrangeWord = "Strange 2", });

                var strange = connection.GetList<StrangeColumnNames>(new { StrangeWord = "Strange 2" });
                strange.Count().IsEqualTo(3);
                connection.Execute("Delete from StrangeColumnNames");
            }
        }

        public void TestGetListPaged()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetListPaged<User>(2, 10, null, null);
                resultlist.Count().IsEqualTo(10);
                resultlist.Skip(4).First().Name.IsEqualTo("Person 14");
                connection.Execute("Delete from Users");
            }
        }

        public async Task TestGetListPagedAsync()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                //the async overload orders its optional parameters (conditions, parameters, orderby)
                var page = (await connection.GetListPagedAsync<User>(2, 10, "where Age >= @Age", new { Age = 5 }, "Age desc")).ToList();
                page.Count.IsEqualTo(10);
                page.First().Age.IsEqualTo(19);
                var named = (await connection.GetListPagedAsync<User>(3, 10, orderby: "Age")).ToList();
                named.First().Age.IsEqualTo(20);

                //an order by passed in the synchronous position is rejected instead of being ignored
                await AssertThrowsAsync<ArgumentException>(() => connection.GetListPagedAsync<User>(1, 10, "where Age > 0", "Age desc"));
                connection.Execute("Delete from Users");
            }
        }

        public void TestGetListPagedWithParameters()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetListPaged<User>(1, 30, "where Age > @Age", null, new { Age = 14 });
                resultlist.Count().IsEqualTo(15);
                resultlist.First().Name.IsEqualTo("Person 15");
                connection.Execute("Delete from Users");
            }
        }


        public void TestGetListPagedWithSpecifiedPrimaryKey()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new StrangeColumnNames { Word = "Word " + x, StrangeWord = "Strange " + x });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetListPaged<StrangeColumnNames>(2, 10, null, null);
                resultlist.Count().IsEqualTo(10);
                resultlist.Skip(4).First().Word.IsEqualTo("Word 14");
                connection.Execute("Delete from StrangeColumnNames");
            }
        }
        public void TestGetListPagedWithWhereClause()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist1 = connection.GetListPaged<User>(1, 3, "Where Name LIKE 'Person 2%'", "age desc");
                resultlist1.Count().IsEqualTo(3);

                var resultlist = connection.GetListPaged<User>(2, 3, "Where Name LIKE 'Person 2%'", "age desc");
                resultlist.Count().IsEqualTo(3);
                resultlist.Skip(1).First().Name.IsEqualTo("Person 25");

                connection.Execute("Delete from Users");
            }
        }

        public void TestDeleteListWithWhereClause()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                connection.DeleteList<User>("Where age > 9");
                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(10);
                connection.Execute("Delete from Users");
            }
        }

        public void TestDeleteListWithWhereObject()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 10);

                connection.DeleteList<User>(new { age = 9 });
                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(9);
                connection.Execute("Delete from Users");
            }
        }

        public void TestDeleteListWithParameters()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 1;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 10);

                connection.DeleteList<User>("where age >= @Age", new { Age = 9 });
                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(8);
                connection.Execute("Delete from Users");
            }
        }

        public void TestDeleteListRejectsEmptyWhereObject()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "Keep me", Age = 10, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });

                //none of these carry a condition, so none of them may delete anything
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>(new { }));
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>((object)null));
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>(5));

                connection.RecordCount<User>().IsEqualTo(1);
                connection.Execute("Delete from Users");
            }
        }

        public void TestDeleteListRejectsConditionsWithoutLeadingWhere()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "Keep me", Age = 10, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });

                AssertThrows<ArgumentException>(() => connection.DeleteList<User>(""));
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>("   "));
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>("age > 9"));
                //'where' appearing later in the text is not a where clause
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>("order by somewhere"));
                AssertThrows<ArgumentException>(() => connection.DeleteList<User>("/* where */"));

                connection.RecordCount<User>().IsEqualTo(1);
                connection.Execute("Delete from Users");
            }
        }

        public async Task TestDeleteListAsync()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 10);

                (await connection.DeleteListAsync<User>(new { age = 9 })).IsEqualTo(1);
                (await connection.DeleteListAsync<User>("where age >= @Age", new { Age = 7 })).IsEqualTo(2);
                connection.RecordCount<User>().IsEqualTo(7);

                //the async overloads share the guards of the sync ones
                AssertThrows<ArgumentException>(() => connection.DeleteListAsync<User>(new { }));
                AssertThrows<ArgumentException>(() => connection.DeleteListAsync<User>("age > 1"));
                connection.RecordCount<User>().IsEqualTo(7);

                connection.Execute("Delete from Users");
            }
        }

        public void TestUpdateAndDeleteThroughBaseClassUseRuntimeType()
        {
            using (var connection = GetOpenConnection())
            {
                var inUsers = new PersonInUsers { Name = "Base A", Age = 1 };
                inUsers.Id = connection.Insert(inUsers).Value;
                connection.Execute("insert into UserWithoutAutoIdentity (Id, Name, Age) values (777, 'Base B', 2)");

                //both calls go through TEntity = PersonBase (columns from the base, table and key from the runtime type);
                //the second must not reuse the SQL cached for the first
                PersonBase a = inUsers;
                PersonBase b = new PersonWithoutIdentity { Id = 777, Name = "Base B", Age = 2 };
                a.Age = 11;
                connection.Update(a).IsEqualTo(1);
                b.Age = 22;
                connection.Update(b).IsEqualTo(1);

                connection.Get<PersonInUsers>(inUsers.Id).Age.IsEqualTo(11);
                connection.Get<PersonWithoutIdentity>(777).Age.IsEqualTo(22);
                connection.RecordCount<PersonInUsers>().IsEqualTo(1);
                connection.RecordCount<PersonWithoutIdentity>().IsEqualTo(1);

                connection.Delete(a).IsEqualTo(1);
                connection.Delete(b).IsEqualTo(1);
                connection.RecordCount<PersonInUsers>().IsEqualTo(0);
                connection.RecordCount<PersonWithoutIdentity>().IsEqualTo(0);
            }
        }

        public async Task TestDeleteUsingInterface()
        {
            using (var connection = GetOpenConnection())
            {
                INameColumn user = new UserWithIName { Name = "Delete Me", Age = 1, ScheduledDayOff = DayOfWeek.Monday, CreatedDate = new DateTime(2000, 1, 1) };
                ((UserWithIName)user).Id = connection.Insert(user).Value;
                INameColumn city = new CityWithIName { Name = "Deleteville", Population = 1 };
                connection.Insert<string, INameColumn>(city);

                //the two entities map to different tables and keys, each delete must target its own
                connection.Delete(user).IsEqualTo(1);
                connection.Delete(city).IsEqualTo(1);
                connection.RecordCount<User>(new { Name = "Delete Me" }).IsEqualTo(0);
                connection.RecordCount<City>(new { Name = "Deleteville" }).IsEqualTo(0);

                //reset the key first: a non zero Id makes Insert return the stale value instead of the new identity
                ((UserWithIName)user).Id = 0;
                ((UserWithIName)user).Id = connection.Insert(user).Value;
                connection.Insert<string, INameColumn>(city);
                (await connection.DeleteAsync(user)).IsEqualTo(1);
                (await connection.DeleteAsync(city)).IsEqualTo(1);
                connection.RecordCount<User>(new { Name = "Delete Me" }).IsEqualTo(0);
                connection.RecordCount<City>(new { Name = "Deleteville" }).IsEqualTo(0);
            }
        }

        public async Task TestNullWhereConditionsOnRecordCountAndDeleteList()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "NoDay1", Age = 1, ScheduledDayOff = null });
                connection.Insert(new User { Name = "NoDay2", Age = 2, ScheduledDayOff = null });
                connection.Insert(new User { Name = "Thursday", Age = 3, ScheduledDayOff = DayOfWeek.Thursday });

                //null values must become "is null", as GetList already does
                connection.RecordCount<User>(new { ScheduledDayOff = (DayOfWeek?)null }).IsEqualTo(2);
                (await connection.RecordCountAsync<User>(new { ScheduledDayOff = (DayOfWeek?)null })).IsEqualTo(2);
                connection.RecordCount<User>(new { ScheduledDayOff = DayOfWeek.Thursday }).IsEqualTo(1);

                //the null and non-null forms share a filter type, so they must be cached separately
                connection.DeleteList<User>(new { ScheduledDayOff = (DayOfWeek?)null }).IsEqualTo(2);
                connection.DeleteList<User>(new { ScheduledDayOff = (DayOfWeek?)DayOfWeek.Thursday }).IsEqualTo(1);
                connection.RecordCount<User>().IsEqualTo(0);
            }
        }

        public async Task TestNullKeyDoesNotLeakIntoLaterUpdatesAndDeletes()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                connection.Execute("Delete from Users", null, transaction);
                connection.Insert(new User { Name = "NoDay", Age = 1, ScheduledDayOff = null }, transaction);
                connection.Insert(new User { Name = "Thursday", Age = 2, ScheduledDayOff = DayOfWeek.Thursday }, transaction);
                var thursday = (int)DayOfWeek.Thursday;
                Func<int?, string> nameOf = day => connection.GetList<UserKeyedByDayOff>(new { ScheduledDayOff = day }, transaction).Single().Name;

                //the null key goes first each time: its "is null" SQL must not be reused for the key that has a value
                (await connection.UpdateAsync(new UserKeyedByDayOff { ScheduledDayOff = null, Name = "NoDay1", Age = 1 }, transaction)).IsEqualTo(1);
                (await connection.UpdateAsync(new UserKeyedByDayOff { ScheduledDayOff = thursday, Name = "Thursday1", Age = 2 }, transaction)).IsEqualTo(1);
                nameOf(null).IsEqualTo("NoDay1");
                nameOf(thursday).IsEqualTo("Thursday1");

                var properties = new[] { "Name" };
                (await connection.UpdateAsync(new UserKeyedByDayOff { ScheduledDayOff = null, Name = "NoDay2" }, properties, transaction)).IsEqualTo(1);
                (await connection.UpdateAsync(new UserKeyedByDayOff { ScheduledDayOff = thursday, Name = "Thursday2" }, properties, transaction)).IsEqualTo(1);
                nameOf(null).IsEqualTo("NoDay2");
                nameOf(thursday).IsEqualTo("Thursday2");

                (await connection.DeleteAsync(new UserKeyedByDayOff { ScheduledDayOff = null }, transaction)).IsEqualTo(1);
                (await connection.DeleteAsync(new UserKeyedByDayOff { ScheduledDayOff = thursday }, transaction)).IsEqualTo(1);

                transaction.Rollback();
            }
        }

        public async Task TestUpdateAsyncHonoursCancelledToken()
        {
            using (var connection = GetOpenConnection())
            {
                var user = new User { Name = "Before", Age = 10 };
                user.Id = connection.Insert(user).Value;
                user.Name = "After";
                var cancelled = new CancellationToken(true);

                await AssertThrowsAsync<OperationCanceledException>(() => connection.UpdateAsync(user, token: cancelled));
                await AssertThrowsAsync<OperationCanceledException>(() => connection.UpdateAsync(user, new[] { "Name" }, token: cancelled));

                connection.Get<User>(user.Id).Name.IsEqualTo("Before");
                connection.Delete<User>(user.Id);
            }
        }

        private static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException)
            {
                return;
            }
            throw new ApplicationException("Expected " + typeof(TException).Name);
        }

        private static void AssertThrows<TException>(Action action) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }
            throw new ApplicationException("Expected " + typeof(TException).Name);
        }

        public void TestRecordCountWhereClause()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(30);
                connection.RecordCount<User>().IsEqualTo(30);

                connection.RecordCount<User>("where age = 10 or age = 11").IsEqualTo(2);


                connection.Execute("Delete from Users");
            }

        }

        public void TestRecordCountWhereObject()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(30);
                connection.RecordCount<User>().IsEqualTo(30);

                connection.RecordCount<User>(new { age = 10 }).IsEqualTo(1);


                connection.Execute("Delete from Users");
            }

        }

        public void TestRecordCountParameters()
        {
            using (var connection = GetOpenConnection())
            {
                int x = 0;
                do
                {
                    connection.Insert(new User { Name = "Person " + x, Age = x, CreatedDate = DateTime.Now, ScheduledDayOff = DayOfWeek.Thursday });
                    x++;
                } while (x < 30);

                var resultlist = connection.GetAll<User>();
                resultlist.Count().IsEqualTo(30);
                connection.RecordCount<User>("where Age > 15").IsEqualTo(14);


                connection.Execute("Delete from Users");
            }

        }

        public void TestInsertWithSpecifiedPrimaryKey()
        {
            using (var connection = GetOpenConnection())
            {
                var id = connection.Insert(new UserWithoutAutoIdentity() { Id = 999, Name = "User999", Age = 10 });
                id.IsEqualTo(999);
                var user = connection.Get<UserWithoutAutoIdentity>(999);
                user.Name.IsEqualTo("User999");
                connection.Execute("Delete from UserWithoutAutoIdentity");
            }
        }

        public async Task TestExplicitKey()
        {
            using (var connection = GetOpenConnection())
            {
                var entity = new UserWithExplicitKey { Id = 4242, Name = "Explicit", Age = 10 };
                connection.Insert(entity).IsEqualTo(4242);
                connection.Get<UserWithExplicitKey>(4242).Name.IsEqualTo("Explicit");

                //the key is the lookup column and must not be part of the SET list
                entity.Age = 11;
                connection.Update(entity).IsEqualTo(1);
                connection.Update(entity, new[] { "Id", "Name" }).IsEqualTo(1);
                connection.Get<UserWithExplicitKey>(4242).Age.IsEqualTo(11);
                connection.RecordCount<UserWithExplicitKey>(new { Id = 4242 }).IsEqualTo(1);

                connection.Delete(entity).IsEqualTo(1);
                (await connection.InsertAsync(new UserWithExplicitKey { Id = 4243, Name = "Async", Age = 1 })).IsEqualTo(4243);
                connection.Delete<UserWithExplicitKey>(4243).IsEqualTo(1);
                connection.RecordCount<UserWithExplicitKey>().IsEqualTo(0);
            }
        }

        public async Task TestGetAllWithinTransaction()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                connection.Insert(new User { Name = "InTransaction", Age = 1 }, transaction);
                connection.GetAll<User>(transaction).Count().IsEqualTo(1);
                (await connection.GetAllAsync<User>(transaction)).Count().IsEqualTo(1);
                (await connection.GetListAsync<User>()).Count().IsEqualTo(1);
                transaction.Rollback();
            }
        }

        public void TestColumnResolverAliasesSelect()
        {
            CrudHelper.SetColumnNameResolver(new StrangeColumnResolver());
            try
            {
                using (var connection = GetOpenConnection())
                {
                    var id = connection.Insert(new StrangeViaResolver { Word = "word", StrangeWord = "strange", KeywordedProperty = "kw" }).Value;

                    //without an alias the colstringstrangeword column would not map back to StrangeWord
                    var row = connection.Get<StrangeViaResolver>(id);
                    row.StrangeWord.IsEqualTo("strange");
                    row.Word.IsEqualTo("word");
                    connection.GetList<StrangeViaResolver>(new { StrangeWord = "strange" }).Single().ItemId.IsEqualTo(id);
                    connection.Delete<StrangeViaResolver>(id).IsEqualTo(1);
                }
            }
            finally
            {
                CrudHelper.SetColumnNameResolver(new CrudHelper.ColumnNameResolver());
            }
        }

#if NET6_0_OR_GREATER
        public void TestDateOnlyAndTimeOnlyAreColumns()
        {
            var columns = CrudHelper.GetScaffoldableProperties<WithDateOnly>().Select(p => p.Name).ToList();
            columns.Contains("Day").IsTrue();
            columns.Contains("Time").IsTrue();
        }
#endif

        public void TestGetListNullableWhere()
        {
            using (var connection = GetOpenConnection())
            {
                connection.Insert(new User { Name = "TestGetListWithoutWhere", Age = 10, ScheduledDayOff = DayOfWeek.Friday });
                connection.Insert(new User { Name = "TestGetListWithoutWhere", Age = 10 });

                //test with null property
                var list = connection.GetList<User>(new { ScheduledDayOff = (DayOfWeek?)null });
                list.Count().IsEqualTo(1);


                // test with db.null value
                list = connection.GetList<User>(new { ScheduledDayOff = DBNull.Value });
                list.Count().IsEqualTo(1);

                connection.Execute("Delete from Users");
            }
        }

        public void TestInsertUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                connection.Insert(newUser, transaction);

                INameColumn newCity = new CityWithIName
                {
                    Name = "Montreal",
                    Population = 5675
                };

                connection.Insert<string, INameColumn>(newCity, transaction);

                var user = connection.GetList<UserWithIName>(new { Name = "Jonathan Larouche" }, transaction).FirstOrDefault();
                user.Age.IsEqualTo(40);
                var city = connection.GetList<CityWithIName>(new { Name = "Montreal" }, transaction).FirstOrDefault();
                city.Population.IsEqualTo(5675);

            }
        }

        public async Task TestInsertAsyncUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                await connection.InsertAsync(newUser, transaction);
                
                var user = connection.GetList<UserWithIName>(new { Name = "Jonathan Larouche" }, transaction).FirstOrDefault();
                user.Age.IsEqualTo(40);

            }
        }

        public void TestUpdateUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                ((UserWithIName)newUser).Id = connection.Insert(newUser, transaction).Value;
                ((UserWithIName)newUser).Age = 41;
                connection.Update(newUser, transaction);

                INameColumn newCity = new CityWithIName
                {
                    Name = "Montreal",
                    Population = 5675
                };

                connection.Insert<string, INameColumn>(newCity, transaction);
                ((CityWithIName)newCity).Population = 6000;
                connection.Update(newCity, transaction);

                var user = connection.GetList<UserWithIName>(new { Name = "Jonathan Larouche" }, transaction).FirstOrDefault();
                user.Age.IsEqualTo(41);
                var city = connection.GetList<CityWithIName>(new { Name = "Montreal" }, transaction).FirstOrDefault();
                city.Population.IsEqualTo(6000);

            }
        }

        public async Task TestUpdateAsyncUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                ((UserWithIName)newUser).Id = connection.Insert(newUser, transaction).Value;
                ((UserWithIName)newUser).Age = 41;
                await connection.UpdateAsync(newUser, transaction);

                INameColumn newCity = new CityWithIName
                {
                    Name = "Montreal",
                    Population = 5675
                };

                connection.Insert<string, INameColumn>(newCity, transaction);
                ((CityWithIName)newCity).Population = 6000;
                await connection.UpdateAsync(newCity, transaction);

                var user = connection.GetList<UserWithIName>(new { Name = "Jonathan Larouche" }, transaction).FirstOrDefault();
                user.Age.IsEqualTo(41);
                var city = connection.GetList<CityWithIName>(new { Name = "Montreal" }, transaction).FirstOrDefault();
                city.Population.IsEqualTo(6000);

            }
        }

        public void TestUpdateUsingGenericLimitedFieldsUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                ((UserWithIName)newUser).Id = connection.Insert(newUser, transaction).Value;

                //only Age is listed, so the changed Name must not reach the database
                ((UserWithIName)newUser).Age = 41;
                newUser.Name = "Changed Name";
                connection.Update(newUser, new[] { "Age" }, transaction).IsEqualTo(1);

                var user = connection.Get<UserWithIName>(((UserWithIName)newUser).Id, transaction);
                user.Age.IsEqualTo(41);
                user.Name.IsEqualTo("Jonathan Larouche");
            }
        }

        public async Task TestUpdateAsyncUsingGenericLimitedFieldsUsingInterface()
        {
            using (var connection = GetOpenConnection())
            using (var transaction = connection.BeginTransaction())
            {
                INameColumn newUser = new UserWithIName
                {
                    Age = 40,
                    Name = "Jonathan Larouche",
                    ScheduledDayOff = DayOfWeek.Sunday,
                    CreatedDate = new DateTime(2000, 1, 1)
                };

                ((UserWithIName)newUser).Id = connection.Insert(newUser, transaction).Value;

                //only Age is listed, so the changed Name must not reach the database
                ((UserWithIName)newUser).Age = 41;
                newUser.Name = "Changed Name";
                (await connection.UpdateAsync(newUser, new[] { "Age" }, transaction)).IsEqualTo(1);

                var user = connection.Get<UserWithIName>(((UserWithIName)newUser).Id, transaction);
                user.Age.IsEqualTo(41);
                user.Name.IsEqualTo("Jonathan Larouche");
            }
        }

        //ignore attribute tests
        //i cheated here and stuffed all of these in one test
        //didn't implement in postgres or mysql tests yet
        public void IgnoreProperties()
        {
            using (var connection = GetOpenConnection())
            {
                var itemId = connection.Insert(new IgnoreColumns() { IgnoreInsert = "OriginalInsert", IgnoreUpdate = "OriginalUpdate", IgnoreSelect = "OriginalSelect", IgnoreAll = "OriginalAll" });
                var item = connection.Get<IgnoreColumns>(itemId);
                //verify insert column was ignored
                item.IgnoreInsert.IsNull();

                //verify select value wasn't selected 
                item.IgnoreSelect.IsNull();

                //verify the column is really there via straight dapper
                var fromDapper = connection.Query<IgnoreColumns>("Select * from IgnoreColumns where Id = @Id", new { Id = itemId }).First();
                fromDapper.IgnoreSelect.IsEqualTo("OriginalSelect");

                //change value and update
                item.IgnoreUpdate = "ChangedUpdate";
                connection.Update(item);

                //verify that update didn't take effect
                item = connection.Get<IgnoreColumns>(itemId);
                item.IgnoreUpdate.IsEqualTo("OriginalUpdate");

                var allColumnDapper = connection.Query<IgnoreColumns>("Select IgnoreAll from IgnoreColumns where Id = @Id", new { Id = itemId }).First();
                allColumnDapper.IgnoreAll.IsNull();

                connection.Delete<IgnoreColumns>(itemId);
            }
        }

    }
}
