using Dapper.MoCrud.Attributes;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Dapper.MoCrud
{
    /// <summary>
    /// Main class for Dapper.MoCrud extensions
    /// </summary>
    public static partial class CrudHelper
    {

        static CrudHelper()
        {
            SetDialect(_dialect);
        }

        private static Dialect _dialect = Dialect.SQLServer;
        private static string _encapsulation;
        private static string _getIdentitySql;
        private static string _getPagedListSql;
        private static string _paramPrefix;

        private static readonly ConcurrentDictionary<Type, string> TableNames = new ConcurrentDictionary<Type, string>();
        private static readonly ConcurrentDictionary<string, string> ColumnNames = new ConcurrentDictionary<string, string>();

        private static readonly ConcurrentDictionary<string, string> StringBuilderCacheDict = new ConcurrentDictionary<string, string>();
        private static bool StringBuilderCacheEnabled = true;

        private static ILogger _logger = null;

        private static ITableNameResolver _tableNameResolver = new TableNameResolver();
        private static IColumnNameResolver _columnNameResolver = new ColumnNameResolver();

        // Generic definitions used by the interface fallbacks. Resolving them through a delegate lets the
        // compiler pick the exact overload, instead of scanning GetMethods() by name and parameter count.
        // The marker type keeps the entity overloads apart from the (object id) ones, which would have the
        // same signature if the definitions were taken with TEntity = object.
        private sealed class RuntimeTypeMarker { }
        private static readonly MethodInfo InsertDefinition =
            ((Func<IDbConnection, RuntimeTypeMarker, IDbTransaction, int?, object>)Insert<object, RuntimeTypeMarker>).Method.GetGenericMethodDefinition();
        private static readonly MethodInfo UpdateDefinition =
            ((Func<IDbConnection, RuntimeTypeMarker, IDbTransaction, int?, int>)Update<RuntimeTypeMarker>).Method.GetGenericMethodDefinition();
        private static readonly MethodInfo UpdateWithPropertiesDefinition =
            ((Func<IDbConnection, RuntimeTypeMarker, IEnumerable<string>, IDbTransaction, int?, int>)Update<RuntimeTypeMarker>).Method.GetGenericMethodDefinition();
        private static readonly MethodInfo DeleteDefinition =
            ((Func<IDbConnection, RuntimeTypeMarker, IDbTransaction, int?, int>)Delete<RuntimeTypeMarker>).Method.GetGenericMethodDefinition();

        // MakeGenericMethod results for the runtime type dispatch, keyed by (definition, entity type, key type)
        private static readonly ConcurrentDictionary<(MethodInfo, Type, Type), MethodInfo> RuntimeTypeMethods = new ConcurrentDictionary<(MethodInfo, Type, Type), MethodInfo>();

        /// <summary>
        /// Append a Cached version of a strinbBuilderAction result based on a cacheKey
        /// </summary>
        /// <param name="sb"></param>
        /// <param name="cacheKey"></param>
        /// <param name="stringBuilderAction"></param>
        private static void StringBuilderCache(StringBuilder sb, string cacheKey, Action<StringBuilder> stringBuilderAction)
        {
            if (StringBuilderCacheEnabled && StringBuilderCacheDict.TryGetValue(cacheKey, out string value))
            {
                sb.Append(value);
                return;
            }

            StringBuilder newSb = new StringBuilder();
            stringBuilderAction(newSb);
            value = newSb.ToString();
            StringBuilderCacheDict.AddOrUpdate(cacheKey, value, (t, v) => value);
            sb.Append(value);
        }

        /// <summary>
        /// <para>Clears the cached SQL fragments and the resolved table and column names</para>
        /// <para>SetDialect, SetTableNameResolver and SetColumnNameResolver call this themselves; call it directly after changing the behaviour of a resolver that is already set</para>
        /// </summary>
        public static void ClearCache()
        {
            StringBuilderCacheDict.Clear();
            TableNames.Clear();
            ColumnNames.Clear();
        }

        // An interface has no columns of its own, so the public methods re-enter themselves with the runtime
        // type. A base class is deliberately NOT dispatched: Insert<TBase>(derived) and Update<TBase>(derived)
        // are documented to touch only the columns TBase declares, while the table and key still come from the
        // runtime type. Cache keys therefore carry both types, see RuntimeTypeKey.
        private static bool NeedsRuntimeTypeDispatch<TEntity>(TEntity entity)
        {
            return typeof(TEntity).IsInterface && entity != null;
        }

        // Key part for SQL whose columns come from TEntity but whose table and key come from the entity's runtime type
        private static string RuntimeTypeKey<TEntity>(TEntity entity)
        {
            var runtimeType = entity.GetType();
            return runtimeType == typeof(TEntity) ? TypeKey(runtimeType) : TypeKey(typeof(TEntity)) + "|as|" + TypeKey(runtimeType);
        }

        private static MethodInfo ForRuntimeType(MethodInfo definition, Type entityType, Type keyType = null)
        {
            return RuntimeTypeMethods.GetOrAdd((definition, entityType, keyType), k =>
                k.Item3 == null ? k.Item1.MakeGenericMethod(k.Item2) : k.Item1.MakeGenericMethod(k.Item3, k.Item2));
        }

        // Assembly qualified so that anonymous types from different assemblies, which share a FullName, get separate entries
        private static string TypeKey(Type type)
        {
            return type.AssemblyQualifiedName ?? type.FullName;
        }

        // Names of the properties whose value is null: BuildWhere emits "is null" for them, so that SQL
        // must be cached apart from the "= @p" form built for the same type with values present
        private static string NullKeySuffix(IEnumerable<PropertyInfo> props, object source)
        {
            if (source == null) return string.Empty;
            var nulls = props
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .Where(p => { var v = p.GetValue(source, null); return v == null || v == DBNull.Value; })
                .Select(p => p.Name)
                .ToArray();
            return nulls.Length == 0 ? string.Empty : "|null:" + string.Join(",", nulls);
        }

        /// <summary>
        /// Returns the current dialect name
        /// </summary>
        /// <returns></returns>
        public static string GetDialect()
        {
            return _dialect.ToString();
        }

        /// <summary>
        /// Sets the database dialect 
        /// </summary>
        /// <param name="dialect"></param>
        public static void SetDialect(Dialect dialect)
        {

            switch (dialect)
            {
                case Dialect.PostgreSQL:
                    _dialect = Dialect.PostgreSQL;
                    _paramPrefix = "@";
                    _encapsulation = "\"{0}\"";
                    _getIdentitySql = string.Format("SELECT LASTVAL() AS id");
                    _getPagedListSql = "Select {SelectColumns} from {TableName} {WhereClause} Order By {OrderBy} LIMIT {RowsPerPage} OFFSET (({PageNumber}-1) * {RowsPerPage})";
                    break;
                case Dialect.SQLite:
                    _dialect = Dialect.SQLite;
                    _paramPrefix = "@";
                    _encapsulation = "\"{0}\"";
                    _getIdentitySql = string.Format("SELECT LAST_INSERT_ROWID() AS id");
                    _getPagedListSql = "Select {SelectColumns} from {TableName} {WhereClause} Order By {OrderBy} LIMIT {RowsPerPage} OFFSET (({PageNumber}-1) * {RowsPerPage})";
                    break;
                case Dialect.MySQL:
                    _dialect = Dialect.MySQL;
                    _paramPrefix = "@";
                    _encapsulation = "`{0}`";
                    _getIdentitySql = string.Format("SELECT LAST_INSERT_ID() AS id");
                    _getPagedListSql = "Select {SelectColumns} from {TableName} {WhereClause} Order By {OrderBy} LIMIT {Offset},{RowsPerPage}";
                    break;
                case Dialect.Oracle:
                    _dialect = Dialect.Oracle;
                    _paramPrefix = ":";
                    _encapsulation = "\"{0}\"";
                    _getIdentitySql = "";
                    _getPagedListSql = "SELECT * FROM (SELECT ROWNUM PagedNUMBER, u.* FROM(SELECT {SelectColumns} from {TableName} {WhereClause} Order By {OrderBy}) u) WHERE PagedNUMBER BETWEEN (({PageNumber}-1) * {RowsPerPage} + 1) AND ({PageNumber} * {RowsPerPage})";
                    break;
                case Dialect.DB2:
                    _dialect = Dialect.DB2;
                    _paramPrefix = "@";
                    _encapsulation = "\"{0}\"";
                    _getIdentitySql = string.Format("SELECT CAST(IDENTITY_VAL_LOCAL() AS DEC(31,0)) AS \"id\" FROM SYSIBM.SYSDUMMY1");
                    _getPagedListSql = "Select * from (Select {SelectColumns}, row_number() over(order by {OrderBy}) as PagedNumber from {TableName} {WhereClause} Order By {OrderBy}) as t where t.PagedNumber between (({PageNumber}-1) * {RowsPerPage} + 1) AND ({PageNumber} * {RowsPerPage})";
                    break;
                case Dialect.SQLServer2012:
                    _dialect = Dialect.SQLServer2012;
                    _paramPrefix = "@";
                    _encapsulation = "[{0}]";
                    _getIdentitySql = string.Format("SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS [id]");
                    _getPagedListSql = "Select {SelectColumns} from {TableName} {WhereClause} Order By {OrderBy} OFFSET {Offset} ROWS FETCH NEXT {RowsPerPage} ROWS ONLY";
                    break;
                default:
                    _dialect = Dialect.SQLServer;
                    _paramPrefix = "@";
                    _encapsulation = "[{0}]";
                    _getIdentitySql = string.Format("SELECT CAST(SCOPE_IDENTITY() AS BIGINT) AS [id]");
                    _getPagedListSql = "SELECT * FROM (SELECT ROW_NUMBER() OVER(ORDER BY {OrderBy}) AS PagedNumber, {SelectColumns} FROM {TableName} {WhereClause}) AS u WHERE PagedNumber BETWEEN (({PageNumber}-1) * {RowsPerPage} + 1) AND ({PageNumber} * {RowsPerPage})";
                    break;
            }

            // cached names and SQL embed the previous dialect's quoting and parameter prefix
            ClearCache();
        }

        public static void SetLogger(ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Sets the table name resolver
        /// </summary>
        /// <param name="resolver">The resolver to use when requesting the format of a table name</param>
        public static void SetTableNameResolver(ITableNameResolver resolver)
        {
            _tableNameResolver = resolver;
            ClearCache();
        }

        /// <summary>
        /// Sets the column name resolver
        /// </summary>
        /// <param name="resolver">The resolver to use when requesting the format of a column name</param>
        public static void SetColumnNameResolver(IColumnNameResolver resolver)
        {
            _columnNameResolver = resolver;
            ClearCache();
        }

        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>By default filters on the Id column</para>
        /// <para>-Id column name can be overridden by adding an attribute on your primary key property [Key]</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns a single entity by a single id from table T</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="id"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Returns a single entity by a single id from table T.</returns>
        public static T Get<T>(this IDbConnection connection, object id, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            DynamicParameters dynParms;

            var sql = get<T>(id, out dynParms);

            return connection.Query<T>(sql, dynParms, transaction, true, commandTimeout).FirstOrDefault();
        }

        private static string get<T>(object id, out DynamicParameters dynParms)
        {
            var currenttype = typeof(T);
            var idProps = GetIdProperties(currenttype).ToList();

            if (!idProps.Any())
            {
                throw new ArgumentException("Get<T> only supports an entity with a [Key] or Id property");
            }

            var name = GetTableName(currenttype);
            var sb = new StringBuilder();
            sb.Append("Select ");
            //create a new empty instance of the type to get the base properties
            BuildSelect(sb, GetScaffoldableProperties<T>().ToArray());
            sb.AppendFormat($" from {name} where ");

            for (var i = 0; i < idProps.Count; i++)
            {
                if (i > 0)
                    sb.Append(" and ");
                sb.AppendFormat($"{GetColumnName(idProps[i])} = {_paramPrefix}{idProps[i].Name}");
            }

            dynParms = new DynamicParameters();
            if (idProps.Count == 1)
            {
                dynParms.Add(_paramPrefix + idProps.First().Name, id);
            }
            else
            {
                foreach (var prop in idProps)
                    dynParms.Add(_paramPrefix + prop.Name, id.GetType().GetProperty(prop.Name).GetValue(id, null));
            }

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Get<{currenttype}>: {sql} with Id: {id}"); }
            if (_logger != null) { _logger.LogTrace($"Get<{currenttype}>: {sql} with Id: {id}"); }

            return sql;
        }


        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>conditions is an SQL where clause and/or order by clause ex: "where name='bob'" or "where age>=@Age"</para>
        /// <para>parameters is an anonymous type to pass in named parameter values: new { Age = 15 }</para>
        /// <para>If conditions does not start with a SQL clause keyword (where, order by, join, ...) it is treated as a string primary key value and the lookup is parameterized, same as Get&lt;T&gt;(object id)</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns the first entity matching the conditions from table T</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="conditions"></param>
        /// <param name="parameters"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Returns the first entity matching the conditions from table T.</returns>
        public static T Get<T>(this IDbConnection connection, string conditions, object parameters = null, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            // A plain value (e.g. a string primary key) must never be concatenated into the SQL.
            // Route it to the parameterized id lookup instead. C# overload resolution always picks
            // this string overload over Get<T>(object id) for string arguments, so the check lives here.
            if (!IsSqlClause(conditions))
                return connection.Get<T>((object)conditions, transaction, commandTimeout);

            string sql = get<T>(conditions);

            return connection.QueryFirstOrDefault<T>(sql, parameters, transaction, commandTimeout);
        }

        private static readonly Regex SqlClauseStart = new Regex(
            @"^\s*(where|order\s+by|group\s+by|having|(inner|left|right|full|cross)?\s*(outer\s+)?join)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        //true when the string is a SQL clause fragment to append to the query, false when it is a plain key value
        internal static bool IsSqlClause(string conditions)
        {
            return conditions != null && SqlClauseStart.IsMatch(conditions);
        }

        private static string get<T>(string conditions)
        {
            var currenttype = typeof(T);
            string name = GetTableName(currenttype);

            var sb = new StringBuilder();
            sb.Append("Select ");
            //create a new empty instance of the type to get the base properties
            BuildSelect(sb, GetScaffoldableProperties<T>().ToArray());
            sb.AppendFormat(" from {0}", name);

            sb.Append(" " + conditions);

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Get<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Get<{currenttype}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Gets every record of the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Supports transaction and command timeout</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Gets a list of all entities</returns>
        public static IEnumerable<T> GetAll<T>(this IDbConnection connection, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            var sql = getList<T>("");

            return connection.Query<T>(sql, null, transaction, true, commandTimeout);
        }

        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>whereConditions is an anonymous type to filter the results ex: new {Category = 1, SubCategory=2}</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns a list of entities that match where conditions</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="whereConditions"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Gets a list of entities with optional exact match where conditions</returns>
        public static IEnumerable<T> GetList<T>(this IDbConnection connection, object whereConditions, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            var sql = getList<T>(whereConditions);

            return connection.Query<T>(sql, whereConditions, transaction, true, commandTimeout);
        }

        private static string getList<T>(object whereConditions)
        {
            var currenttype = typeof(T);
            var name = GetTableName(currenttype);

            var sb = new StringBuilder();
            var whereprops = GetAllProperties(whereConditions).ToArray();
            sb.Append("Select ");
            //create a new empty instance of the type to get the base properties
            BuildSelect(sb, GetScaffoldableProperties<T>().ToArray());
            sb.AppendFormat(" from {0}", name);

            if (whereprops.Any())
            {
                sb.Append(" where ");
                BuildWhere<T>(sb, whereprops, whereConditions);
            }

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"GetList<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"GetList<{currenttype}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>conditions is an SQL where clause and/or order by clause ex: "where name='bob'" or "where age>=@Age"</para>
        /// <para>parameters is an anonymous type to pass in named parameter values: new { Age = 15 }</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns a list of entities that match where conditions</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="conditions"></param>
        /// <param name="parameters"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Gets a list of entities with optional SQL where conditions</returns>
        public static IEnumerable<T> GetList<T>(this IDbConnection connection, string conditions, object parameters = null, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            var sql = getList<T>(conditions);

            return connection.Query<T>(sql, parameters, transaction, true, commandTimeout);
        }

        private static string getList<T>(string conditions)
        {
            var currenttype = typeof(T);
            var name = GetTableName(currenttype);

            var sb = new StringBuilder();
            sb.Append("Select ");
            //create a new empty instance of the type to get the base properties
            BuildSelect(sb, GetScaffoldableProperties<T>().ToArray());
            sb.AppendFormat(" from {0}", name);

            sb.Append(" " + conditions);

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"GetList<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"GetList<{currenttype}>: {sql}"); }

            return sql;
        }


        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>conditions is an SQL where clause ex: "where name='bob'" or "where age>=@Age" - not required </para>
        /// <para>orderby is a column or list of columns to order by ex: "lastname, age desc" - not required - default is by primary key</para>
        /// <para>parameters is an anonymous type to pass in named parameter values: new { Age = 15 }</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns a list of entities that match where conditions</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="pageNumber"></param>
        /// <param name="rowsPerPage"></param>
        /// <param name="conditions"></param>
        /// <param name="orderby"></param>
        /// <param name="parameters"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Gets a paged list of entities with optional exact match where conditions</returns>
        public static IEnumerable<T> GetListPaged<T>(this IDbConnection connection, int pageNumber, int rowsPerPage, string conditions, string orderby, object parameters = null, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            string query = getListPaged<T>(pageNumber, rowsPerPage, conditions, ref orderby);

            return connection.Query<T>(query, parameters, transaction, true, commandTimeout);
        }

        private static string getListPaged<T>(int pageNumber, int rowsPerPage, string conditions, ref string orderby)
        {
            if (string.IsNullOrEmpty(_getPagedListSql))
                throw new Exception("GetListPage is not supported with the current SQL Dialect");

            if (pageNumber < 1)
                throw new Exception("Page must be greater than 0");

            var currenttype = typeof(T);
            var idProps = GetIdProperties(currenttype).ToList();
            if (!idProps.Any())
                throw new ArgumentException("Entity must have at least one [Key] property");

            var name = GetTableName(currenttype);
            var sb = new StringBuilder();
            var query = _getPagedListSql;
            if (string.IsNullOrEmpty(orderby))
            {
                orderby = GetColumnName(idProps.First());
            }

            //create a new empty instance of the type to get the base properties
            BuildSelect(sb, GetScaffoldableProperties<T>().ToArray());
            query = query.Replace("{SelectColumns}", sb.ToString());
            query = query.Replace("{TableName}", name);
            query = query.Replace("{PageNumber}", pageNumber.ToString());
            query = query.Replace("{RowsPerPage}", rowsPerPage.ToString());
            query = query.Replace("{OrderBy}", orderby);
            query = query.Replace("{WhereClause}", conditions);
            query = query.Replace("{Offset}", ((pageNumber - 1) * rowsPerPage).ToString());

            if (Debugger.IsAttached) { Trace.WriteLine($"GetListPaged<{currenttype}>: {query}"); }
            if (_logger != null) { _logger.LogTrace($"GetListPaged<{currenttype}>: {query}"); }

            return query;
        }

        /// <summary>
        /// <para>Inserts a row into the database</para>
        /// <para>By default inserts into the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Insert filters out Id column and any columns with the [Key] attribute</para>
        /// <para>Properties marked with attribute [Editable(false)] and complex types are ignored</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns the ID (primary key) of the newly inserted record if it is identity using the int? type, otherwise null</para>
        /// </summary>
        /// <param name="connection"></param>
        /// <param name="entityToInsert"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The ID (primary key) of the newly inserted record if it is identity using the int? type, otherwise null</returns>
        public static int? Insert<TEntity>(this IDbConnection connection, TEntity entityToInsert, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            return Insert<int?, TEntity>(connection, entityToInsert, transaction, commandTimeout);
        }

        /// <summary>
        /// <para>Inserts a row into the database, using ONLY the properties defined by TEntity</para>
        /// <para>By default inserts into the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Insert filters out Id column and any columns with the [Key] attribute</para>
        /// <para>Properties marked with attribute [Editable(false)] and complex types are ignored</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns the ID (primary key) of the newly inserted record if it is identity using the defined type, otherwise null</para>
        /// </summary>
        /// <param name="connection"></param>
        /// <param name="entityToInsert"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The ID (primary key) of the newly inserted record if it is identity using the defined type, otherwise null</returns>
        public static TKey Insert<TKey, TEntity>(this IDbConnection connection, TEntity entityToInsert, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            if (NeedsRuntimeTypeDispatch(entityToInsert))
            {
                return (TKey)ForRuntimeType(InsertDefinition, entityToInsert.GetType(), typeof(TKey))
                    .Invoke(null, new object[] { connection, entityToInsert, transaction, commandTimeout });
            }

            List<PropertyInfo> idProps;
            bool keyHasPredefinedValue;
            Type keytype;
            string sql = insert<TKey, TEntity>(entityToInsert, out idProps, out keyHasPredefinedValue, out keytype);

            if (keytype == typeof(Guid) || keyHasPredefinedValue)
            {
                connection.Execute(sql, entityToInsert, transaction, commandTimeout);
                return (TKey)idProps.First().GetValue(entityToInsert, null);
            }

            var r = connection.Query(sql, entityToInsert, transaction, true, commandTimeout);
            var id = r.First().id;
            if (id == null)
                throw new InvalidOperationException("Insert<T> did not get an identity value back from the database; mark the key [Required] when you assign it yourself");
            return (TKey)id;
        }

        private static string insert<TKey, TEntity>(TEntity entityToInsert, out List<PropertyInfo> idProps, out bool keyHasPredefinedValue, out Type keytype)
        {
            idProps = GetIdProperties(entityToInsert).ToList();
            if (!idProps.Any())
                throw new ArgumentException("Insert<T> only supports an entity with a [Key] or Id property");

            keyHasPredefinedValue = false;
            var baseType = typeof(TKey);
            var underlyingType = Nullable.GetUnderlyingType(baseType);
            keytype = underlyingType ?? baseType;
            var isIntegralKey = keytype == typeof(int) || keytype == typeof(uint) || keytype == typeof(long) || keytype == typeof(ulong) || keytype == typeof(short) || keytype == typeof(ushort);
            if (!isIntegralKey && keytype != typeof(Guid) && keytype != typeof(string))
            {
                throw new Exception("Invalid return type");
            }

            var name = GetTableName(entityToInsert);
            var sb = new StringBuilder();
            sb.AppendFormat("insert into {0}", name);
            sb.Append(" (");
            BuildInsertParameters<TEntity>(sb);
            sb.Append(") ");
            sb.Append("values");
            sb.Append(" (");
            BuildInsertValues<TEntity>(sb);
            sb.Append(")");

            if (keytype == typeof(Guid))
            {
                var guidvalue = (Guid)idProps.First().GetValue(entityToInsert, null);
                if (guidvalue == Guid.Empty)
                {
                    var newguid = SequentialGuid();
                    idProps.First().SetValue(entityToInsert, newguid, null);
                }
                else
                {
                    keyHasPredefinedValue = true;
                }
                sb.Append(";select '" + idProps.First().GetValue(entityToInsert, null) + "' as id");
            }

            // An integral key is generated by the database whenever it is not part of the insert, whatever
            // value the entity happens to hold (e.g. an Id left over from an earlier insert). Only a key that
            // is actually inserted, or a dialect without identity read-back, returns the entity's own value.
            if (isIntegralKey && !IsInsertedColumn(idProps.First()) && !string.IsNullOrEmpty(_getIdentitySql))
            {
                sb.Append(";" + _getIdentitySql);
            }
            else if (keytype != typeof(Guid))
            {
                keyHasPredefinedValue = true;
            }

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Insert<{baseType}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Insert<{baseType}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Updates a record or records in the database with only the properties of TEntity</para>
        /// <para>By default updates records in the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Updates records where the Id property and properties with the [Key] attribute match those in the database.</para>
        /// <para>Properties marked with attribute [Editable(false)] and complex types are ignored</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns number of rows affected</para>
        /// </summary>
        /// <param name="connection"></param>
        /// <param name="entityToUpdate"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of affected records</returns>
        public static int Update<TEntity>(this IDbConnection connection, TEntity entityToUpdate, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            if (NeedsRuntimeTypeDispatch(entityToUpdate))
            {
                return (int)ForRuntimeType(UpdateDefinition, entityToUpdate.GetType())
                    .Invoke(null, new object[] { connection, entityToUpdate, transaction, commandTimeout });
            }

            string sql = update(entityToUpdate);

            return connection.Execute(sql, entityToUpdate, transaction, commandTimeout);
        }

        private static string update<TEntity>(TEntity entityToUpdate)
        {
            var idProps = GetIdProperties(entityToUpdate).ToList();

            if (!idProps.Any())
                throw new ArgumentException("Entity must have at least one [Key] or Id property");

            var sb = new StringBuilder();
            StringBuilderCache(sb, $"{RuntimeTypeKey(entityToUpdate)}|Update{NullKeySuffix(idProps, entityToUpdate)}", tmpSb =>
            {
                var name = GetTableName(entityToUpdate);

                tmpSb.AppendFormat("update {0}", name);

                tmpSb.AppendFormat(" set ");
                BuildUpdateSet(entityToUpdate, tmpSb);
                tmpSb.Append(" where ");
                BuildWhere<TEntity>(tmpSb, idProps, entityToUpdate);
            });

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Update: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Update: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Updates a record or records in the database with only the properties of TEntity</para>
        /// <para>By default updates records in the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Updates records where the Id property and properties with the [Key] attribute match those in the database.</para>
        /// <para>Properties marked with properties param are ignored</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns number of rows affected</para>
        /// </summary>
        /// <param name="connection"></param>
        /// <param name="entityToUpdate"></param>
        /// <param name="properties"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of affected records</returns>
        public static int Update<TEntity>(this IDbConnection connection, TEntity entityToUpdate, IEnumerable<string> properties, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            if (NeedsRuntimeTypeDispatch(entityToUpdate))
            {
                return (int)ForRuntimeType(UpdateWithPropertiesDefinition, entityToUpdate.GetType())
                    .Invoke(null, new object[] { connection, entityToUpdate, properties, transaction, commandTimeout });
            }

            string sql = update(entityToUpdate, properties);

            return connection.Execute(sql, entityToUpdate, transaction, commandTimeout);
        }

        private static string update<TEntity>(TEntity entityToUpdate, IEnumerable<string> properties)
        {
            var idProps = GetIdProperties(entityToUpdate).ToList();

            if (!idProps.Any())
                throw new ArgumentException("Entity must have at least one [Key] or Id property");

            var propertyfilter = properties.ToList();
            propertyfilter.Sort();

            var sb = new StringBuilder();
            StringBuilderCache(sb, $"{RuntimeTypeKey(entityToUpdate)}|Update|{string.Join("|", propertyfilter)}{NullKeySuffix(idProps, entityToUpdate)}", tmpSb =>
            {
                var name = GetTableName(entityToUpdate);

                tmpSb.AppendFormat("update {0}", name);

                tmpSb.AppendFormat(" set ");
                var nonIdProps = GetUpdateableProperties(entityToUpdate).ToArray();

                var setList = new List<string>();
                for (var i = 0; i < nonIdProps.Length; i++)
                {
                    var property = nonIdProps[i];

                    if (propertyfilter.Contains(property.Name))
                    {
                        setList.Add($"{GetColumnName(property)} = {_paramPrefix}{property.Name}");

                        //tmpSb.AppendFormat($"{GetColumnName(property)} = {_paramPrefix}{property.Name}");
                        //if (i < nonIdProps.Length - 1)
                        //    tmpSb.AppendFormat(", ");
                    }
                }

                tmpSb.Append(string.Join(",", setList));

                tmpSb.Append(" where ");
                BuildWhere<TEntity>(tmpSb, idProps, entityToUpdate);
            });

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Update: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Update: {sql}"); }

            return sql;
        }


        /// <summary>
        /// <para>Deletes a record or records in the database that match the object passed in</para>
        /// <para>-By default deletes records in the table matching the class name</para>
        /// <para>Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>Returns the number of records affected</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="entityToDelete"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of records affected</returns>
        public static int Delete<TEntity>(this IDbConnection connection, TEntity entityToDelete, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            if (NeedsRuntimeTypeDispatch(entityToDelete))
            {
                return (int)ForRuntimeType(DeleteDefinition, entityToDelete.GetType())
                    .Invoke(null, new object[] { connection, entityToDelete, transaction, commandTimeout });
            }

            string sql = delete(entityToDelete);

            return connection.Execute(sql, entityToDelete, transaction, commandTimeout);
        }

        private static string delete<TEntity>(TEntity entityToDelete)
        {
            var idProps = GetIdProperties(entityToDelete).ToList();

            if (!idProps.Any())
                throw new ArgumentException("Entity must have at least one [Key] or Id property");

            var sb = new StringBuilder();
            StringBuilderCache(sb, $"{RuntimeTypeKey(entityToDelete)}|Delete{NullKeySuffix(idProps, entityToDelete)}", tmpSb =>
            {
                var name = GetTableName(entityToDelete);

                tmpSb.AppendFormat("delete from {0}", name);

                tmpSb.Append(" where ");
                BuildWhere<TEntity>(tmpSb, idProps, entityToDelete);
            });

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Delete: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Delete: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Deletes a record or records in the database by ID</para>
        /// <para>By default deletes records in the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Deletes records where the Id property and properties with the [Key] attribute match those in the database</para>
        /// <para>The number of records affected</para>
        /// <para>Supports transaction and command timeout</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="id"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of records affected</returns>
        public static int Delete<TEntity>(this IDbConnection connection, object id, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            DynamicParameters dynParms;
            string sql = delete<TEntity>(id, out dynParms);

            return connection.Execute(sql, dynParms, transaction, commandTimeout);
        }

        private static string delete<TEntity>(object id, out DynamicParameters dynParms)
        {
            var currenttype = typeof(TEntity);
            var idProps = GetIdProperties(currenttype).ToList();

            if (!idProps.Any())
                throw new ArgumentException("Delete<T> only supports an entity with a [Key] or Id property");

            var name = GetTableName(currenttype);

            var sb = new StringBuilder();
            sb.AppendFormat("Delete from {0} where ", name);

            for (var i = 0; i < idProps.Count; i++)
            {
                if (i > 0)
                    sb.Append(" and ");
                sb.AppendFormat("{0} = {1}", GetColumnName(idProps[i]), _paramPrefix + idProps[i].Name);
            }

            dynParms = new DynamicParameters();
            if (idProps.Count == 1)
            {
                dynParms.Add(_paramPrefix + idProps.First().Name, id);
            }
            else
            {
                foreach (var prop in idProps)
                    dynParms.Add(_paramPrefix + prop.Name, id.GetType().GetProperty(prop.Name).GetValue(id, null));
            }

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"Delete<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"Delete<{currenttype}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Deletes a list of records in the database</para>
        /// <para>By default deletes records in the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Deletes records where that match the where clause</para>
        /// <para>whereConditions is an anonymous type to filter the results ex: new {Category = 1, SubCategory=2}</para>
        /// <para>whereConditions must carry at least one property; an empty filter throws instead of deleting every row</para>
        /// <para>The number of records affected</para>
        /// <para>Supports transaction and command timeout</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="whereConditions"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of records affected</returns>
        public static int DeleteList<TEntity>(this IDbConnection connection, object whereConditions, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            string sql = deleteList<TEntity>(whereConditions);

            return connection.Execute(sql, whereConditions, transaction, commandTimeout);
        }

        private static string deleteList<TEntity>(object whereConditions)
        {
            var currenttype = typeof(TEntity);

            // An empty filter must never turn into an unfiltered delete. Callers that really want
            // every row deleted can say so with the string overload ("where 1=1").
            var whereprops = GetAllProperties(whereConditions).Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToArray();
            if (!whereprops.Any())
                throw new ArgumentException("DeleteList<T> requires at least one condition; pass an object with properties, or use the where clause overload to delete every row explicitly");

            var sb = new StringBuilder();
            StringBuilderCache(sb, $"{TypeKey(currenttype)}|DeleteWhere|{TypeKey(whereConditions.GetType())}{NullKeySuffix(whereprops, whereConditions)}", tmpSb =>
            {
                var name = GetTableName(currenttype);

                tmpSb.AppendFormat("Delete from {0}", name);
                tmpSb.Append(" where ");
                BuildWhere<TEntity>(tmpSb, whereprops, whereConditions);
            });

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"DeleteList<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"DeleteList<{currenttype}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>Deletes a list of records in the database</para>
        /// <para>By default deletes records in the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Deletes records where that match the where clause</para>
        /// <para>conditions is an SQL where clause and must start with the WHERE keyword ex: "where name='bob'" or "where age>=@Age"</para>
        /// <para>parameters is an anonymous type to pass in named parameter values: new { Age = 15 }</para>
        /// <para>Supports transaction and command timeout</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="conditions"></param>
        /// <param name="parameters"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>The number of records affected</returns>
        public static int DeleteList<T>(this IDbConnection connection, string conditions, object parameters = null, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            string sql = deleteList<T>(conditions);

            return connection.Execute(sql, parameters, transaction, commandTimeout);
        }

        private static readonly Regex DeleteWhereStart = new Regex(@"^\s*where\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // The caller's raw conditions are not cached: they may embed literal values, so caching
        // them would grow without bound and would also skip the validation on later calls.
        private static string deleteList<T>(string conditions)
        {
            if (string.IsNullOrWhiteSpace(conditions))
                throw new ArgumentException("DeleteList<T> requires a where clause");
            if (!DeleteWhereStart.IsMatch(conditions))
                throw new ArgumentException("DeleteList<T> requires a where clause and must start with the WHERE keyword");

            var currenttype = typeof(T);
            var name = GetTableName(currenttype);

            var sb = new StringBuilder();
            sb.AppendFormat("Delete from {0}", name);
            sb.Append(" " + conditions);

            var sql = sb.ToString();

            if (Debugger.IsAttached) { Trace.WriteLine($"DeleteList<{currenttype}>: {sql}"); }
            if (_logger != null) { _logger.LogTrace($"DeleteList<{currenttype}>: {sql}"); }

            return sql;
        }

        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Returns a number of records entity by a single id from table T</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>conditions is an SQL where clause ex: "where name='bob'" or "where age>=@Age" - not required </para>
        /// <para>parameters is an anonymous type to pass in named parameter values: new { Age = 15 }</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="conditions"></param>
        /// <param name="parameters"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Returns a count of records.</returns>
        public static int RecordCount<T>(this IDbConnection connection, string conditions = "", object parameters = null, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            var currenttype = typeof(T);
            var name = GetTableName(currenttype);
            var sb = new StringBuilder();
            sb.Append("Select count(1)");
            sb.AppendFormat(" from {0}", name);
            sb.Append(" " + conditions);

            if (Debugger.IsAttached) { Trace.WriteLine($"RecordCount<{currenttype}>: {sb}"); }
            if (_logger != null) { _logger.LogTrace($"RecordCount<{currenttype}>: {sb}"); }

            return connection.ExecuteScalar<int>(sb.ToString(), parameters, transaction, commandTimeout);
        }

        /// <summary>
        /// <para>By default queries the table matching the class name</para>
        /// <para>-Table name can be overridden by adding an attribute on your class [Table("YourTableName")]</para>
        /// <para>Returns a number of records entity by a single id from table T</para>
        /// <para>Supports transaction and command timeout</para>
        /// <para>whereConditions is an anonymous type to filter the results ex: new {Category = 1, SubCategory=2}</para>
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="connection"></param>
        /// <param name="whereConditions"></param>
        /// <param name="transaction"></param>
        /// <param name="commandTimeout"></param>
        /// <returns>Returns a count of records.</returns>
        public static int RecordCount<T>(this IDbConnection connection, object whereConditions, IDbTransaction transaction = null, int? commandTimeout = null)
        {
            var currenttype = typeof(T);
            var name = GetTableName(currenttype);

            var sb = new StringBuilder();
            var whereprops = GetAllProperties(whereConditions).ToArray();
            sb.Append("Select count(1)");
            sb.AppendFormat(" from {0}", name);
            if (whereprops.Any())
            {
                sb.Append(" where ");
                BuildWhere<T>(sb, whereprops, whereConditions);
            }

            if (Debugger.IsAttached) { Trace.WriteLine($"RecordCount<{currenttype}>: {sb}"); }
            if (_logger != null) { _logger.LogTrace($"RecordCount<{currenttype}>: {sb}"); }

            return connection.ExecuteScalar<int>(sb.ToString(), whereConditions, transaction, commandTimeout);
        }

        //build update statement based on list on an entity
        private static void BuildUpdateSet<T>(T entityToUpdate, StringBuilder masterSb)
        {
            StringBuilderCache(masterSb, $"{TypeKey(typeof(T))}|BuildUpdateSet", sb =>
            {
                var nonIdProps = GetUpdateableProperties(entityToUpdate).ToArray();

                for (var i = 0; i < nonIdProps.Length; i++)
                {
                    var property = nonIdProps[i];

                    sb.AppendFormat($"{GetColumnName(property)} = {_paramPrefix}{property.Name}");
                    if (i < nonIdProps.Length - 1)
                        sb.AppendFormat(", ");
                }
            });
        }

        //build select clause based on list of properties skipping ones with the IgnoreSelect and NotMapped attribute
        private static void BuildSelect(StringBuilder masterSb, IEnumerable<PropertyInfo> props)
        {
            StringBuilderCache(masterSb, $"{props.CacheKey()}|BuildSelect", sb =>
            {
                var propertyInfos = props as IList<PropertyInfo> ?? props.ToList();
                var addedAny = false;
                for (var i = 0; i < propertyInfos.Count(); i++)
                {
                    var property = propertyInfos.ElementAt(i);

                    if (property.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(IgnoreSelectAttribute).Name || attr.GetType().Name == typeof(NotMappedAttribute).Name)) continue;

                    if (addedAny)
                        sb.Append(",");
                    var columnName = GetColumnName(property);
                    sb.Append(columnName);
                    //when the column name differs from the property name (a [Column] attribute or a custom
                    //resolver) alias it back to the property name so that Dapper maps the result
                    if (columnName != property.Name && columnName != Encapsulate(property.Name))
                        sb.Append(" as " + Encapsulate(property.Name));
                    addedAny = true;
                }
            });
        }

        private static void BuildWhere<TEntity>(StringBuilder sb, IEnumerable<PropertyInfo> idProps, object whereConditions = null)
        {
            var propertyInfos = idProps.ToArray();
            for (var i = 0; i < propertyInfos.Count(); i++)
            {
                var useIsNull = false;

                //match up generic properties to source entity properties to allow fetching of the column attribute
                //the anonymous object used for search doesn't have the custom attributes attached to them so this allows us to build the correct where clause
                //by converting the model type to the database column name via the column attribute
                var propertyToUse = propertyInfos.ElementAt(i);
                var sourceProperties = GetScaffoldableProperties<TEntity>().ToArray();
                for (var x = 0; x < sourceProperties.Count(); x++)
                {
                    if (sourceProperties.ElementAt(x).Name == propertyToUse.Name)
                    {
                        if (whereConditions != null && propertyToUse.CanRead && (propertyToUse.GetValue(whereConditions, null) == null || propertyToUse.GetValue(whereConditions, null) == DBNull.Value))
                        {
                            useIsNull = true;
                        }
                        propertyToUse = sourceProperties.ElementAt(x);
                        break;
                    }
                }
                sb.AppendFormat(
                    useIsNull ? "{0} is null" : "{0} = {1}",
                    GetColumnName(propertyToUse),
                    _paramPrefix + propertyToUse.Name);

                if (i < propertyInfos.Count() - 1)
                    sb.AppendFormat(" and ");
            }
        }

        //build insert values which include all properties in the class that are:
        //Not named Id
        //Not marked with the Editable(false) attribute
        //Not marked with the [Key] attribute (without required attribute)
        //Not marked with [IgnoreInsert]
        //Not marked with [NotMapped]
        //true when the property becomes a column of the generated INSERT; shared by the column list, the
        //value list and the key handling in insert() so that the three never disagree
        private static bool IsInsertedColumn(PropertyInfo property)
        {
            var attributes = property.GetCustomAttributes(true);
            //a [Required] or [ExplicitKey] key is assigned by the caller, so it is inserted like any other column
            var isAssignedKey = attributes.Any(attr => attr.GetType().Name == typeof(RequiredAttribute).Name || attr.GetType().Name == typeof(ExplicitKeyAttribute).Name);

            if (property.PropertyType != typeof(Guid) && property.PropertyType != typeof(string)
                  && attributes.Any(attr => attr.GetType().Name == typeof(KeyAttribute).Name)
                  && !isAssignedKey)
                return false;
            if (attributes.Any(attr =>
                attr.GetType().Name == typeof(IgnoreInsertAttribute).Name ||
                attr.GetType().Name == typeof(NotMappedAttribute).Name ||
                attr.GetType().Name == typeof(ReadOnlyAttribute).Name && IsReadOnly(property)))
                return false;
            if (property.Name.Equals("Id", StringComparison.OrdinalIgnoreCase) && !isAssignedKey && property.PropertyType != typeof(Guid))
                return false;

            return true;
        }

        private static void BuildInsertValues<T>(StringBuilder masterSb)
        {
            StringBuilderCache(masterSb, $"{TypeKey(typeof(T))}|BuildInsertValues", sb =>
            {

                var props = GetScaffoldableProperties<T>().ToArray();
                for (var i = 0; i < props.Count(); i++)
                {
                    var property = props.ElementAt(i);
                    if (!IsInsertedColumn(property)) continue;

                    sb.AppendFormat("{0}", _paramPrefix + property.Name);
                    if (i < props.Count() - 1)
                        sb.Append(", ");
                }
                if (sb.ToString().EndsWith(", "))
                    sb.Remove(sb.Length - 2, 2);
            });
        }

        //build insert parameters which include all properties in the class that are not:
        //marked with the Editable(false) attribute
        //marked with the [Key] attribute
        //marked with [IgnoreInsert]
        //named Id
        //marked with [NotMapped]
        private static void BuildInsertParameters<T>(StringBuilder masterSb)
        {
            StringBuilderCache(masterSb, $"{TypeKey(typeof(T))}|BuildInsertParameters", sb =>
            {
                var props = GetScaffoldableProperties<T>().ToArray();

                for (var i = 0; i < props.Count(); i++)
                {
                    var property = props.ElementAt(i);
                    if (!IsInsertedColumn(property)) continue;

                    sb.Append(GetColumnName(property));
                    if (i < props.Count() - 1)
                        sb.Append(", ");
                }
                if (sb.ToString().EndsWith(", "))
                    sb.Remove(sb.Length - 2, 2);
            });
        }

        //Get all properties in an entity
        public static IEnumerable<PropertyInfo> GetAllProperties<T>(T entity) where T : class
        {
            if (entity == null) return new PropertyInfo[0];
            return entity.GetType().GetProperties();
        }

        //Get all properties that are not decorated with the Editable(false) attribute
        public static IEnumerable<PropertyInfo> GetScaffoldableProperties<T>()
        {
            IEnumerable<PropertyInfo> props = typeof(T).GetProperties();

            props = props.Where(p => p.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(EditableAttribute).Name && !IsEditable(p)) == false);

            return props.Where(p =>
                p.PropertyType.IsSimpleType()
                || IsEditable(p)
                || IsConvertible(p)
                || IsDefinedColumn(p));
        }

        //Determine if the Attribute has an AllowEdit key and return its boolean state
        public static bool IsEditable(PropertyInfo pi)
        {
            return pi.GetAttributeNamed(typeof(EditableAttribute).Name)?.AllowEdit ?? false;
        }

        // a property that is `IConvertible` can be in the SELECT and the value then converted appropriately
        private static bool IsConvertible(PropertyInfo pi)
        {
            var propertyType = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
            return _convertible.IsAssignableFrom(propertyType);
        }

        private static readonly Type _convertible = typeof(IConvertible);

        private static bool IsDefinedColumn(PropertyInfo pi)
        {
            return pi.GetAttributeNamed(typeof(ColumnAttribute).Name) != null
                || pi.GetAttributeNamed(typeof(KeyAttribute).Name) != null;
        }

        //Determine if the Attribute has an IsReadOnly key and return its boolean state
        public static bool IsReadOnly(PropertyInfo pi)
        {
            return pi.GetAttributeNamed(typeof(ReadOnlyAttribute).Name)?.IsReadOnly ?? false;
        }

        //Get all properties that are:
        //Not named Id
        //Not marked with the Key attribute
        //Not marked ReadOnly
        //Not marked IgnoreInsert
        //Not marked NotMapped
        public static IEnumerable<PropertyInfo> GetUpdateableProperties<T>(T entity)
        {
            var updateableProperties = GetScaffoldableProperties<T>();
            //remove ones with ID
            updateableProperties = updateableProperties.Where(p => !p.Name.Equals("Id", StringComparison.OrdinalIgnoreCase));
            //remove ones with key or explicit key attribute
            updateableProperties = updateableProperties.Where(p => p.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(KeyAttribute).Name || attr.GetType().Name == typeof(ExplicitKeyAttribute).Name) == false);
            //remove ones that are readonly
            updateableProperties = updateableProperties.Where(p => p.GetCustomAttributes(true).Any(attr => (attr.GetType().Name == typeof(ReadOnlyAttribute).Name) && IsReadOnly(p)) == false);
            //remove ones with IgnoreUpdate attribute
            updateableProperties = updateableProperties.Where(p => p.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(IgnoreUpdateAttribute).Name) == false);
            //remove ones that are not mapped
            updateableProperties = updateableProperties.Where(p => p.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(NotMappedAttribute).Name) == false);

            return updateableProperties;
        }

        //Get all properties that are named Id or have the Key attribute
        //For Inserts and updates we have a whole entity so this method is used
        public static IEnumerable<PropertyInfo> GetIdProperties(object entity)
        {
            var type = entity.GetType();
            return GetIdProperties(type);
        }

        //Get all properties that are named Id or have the Key attribute
        //For Get(id) and Delete(id) we don't have an entity, just the type so this method is used
        public static IEnumerable<PropertyInfo> GetIdProperties(Type type)
        {
            //[ExplicitKey] marks a key whose value the caller assigns; it is a key for every lookup and is always inserted
            var tp = type.GetProperties().Where(p => p.GetCustomAttributes(true).Any(attr => attr.GetType().Name == typeof(KeyAttribute).Name || attr.GetType().Name == typeof(ExplicitKeyAttribute).Name)).ToList();
            return tp.Any() ? tp : type.GetProperties().Where(p => p.Name.Equals("Id", StringComparison.OrdinalIgnoreCase));
        }

        //Gets the table name for this entity
        //For Inserts and updates we have a whole entity so this method is used
        //Uses class name by default and overrides if the class has a Table attribute
        public static string GetTableName(object entity)
        {
            var type = entity.GetType();
            return GetTableName(type);
        }

        //Gets the table name for this type
        //For Get(id) and Delete(id) we don't have an entity, just the type so this method is used
        //Use dynamic type to be able to handle both our Table-attribute and the DataAnnotation
        //Uses class name by default and overrides if the class has a Table attribute
        public static string GetTableName(Type type)
        {
            string tableName;

            if (TableNames.TryGetValue(type, out tableName))
                return tableName;

            tableName = _tableNameResolver.ResolveTableName(type);

            TableNames.AddOrUpdate(type, tableName, (t, v) => tableName);

            return tableName;
        }

        public static string GetColumnName(PropertyInfo propertyInfo)
        {
            string columnName, key = string.Format("{0}.{1}", propertyInfo.DeclaringType, propertyInfo.Name);

            if (ColumnNames.TryGetValue(key, out columnName))
                return columnName;

            columnName = _columnNameResolver.ResolveColumnName(propertyInfo);

            ColumnNames.AddOrUpdate(key, columnName, (t, v) => columnName);

            return columnName;
        }

        public static string GetColumnName(Type type, string name)
        {
            string columnName, key = string.Format("{0}.{1}", type, name);

            if (ColumnNames.TryGetValue(key, out columnName))
            {
                return columnName;
            }

            PropertyInfo propertyInfo = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            columnName = _columnNameResolver.ResolveColumnName(propertyInfo);

            ColumnNames.AddOrUpdate(key, columnName, (t, v) => columnName);

            return columnName;
        }

        public static string Encapsulate(string databaseword)
        {
            return string.Format(_encapsulation, databaseword);
        }
        /// <summary>
        /// Generates a GUID based on the current date/time
        /// http://stackoverflow.com/questions/1752004/sequential-guid-generator-c-sharp
        /// </summary>
        /// <returns></returns>
        public static Guid SequentialGuid()
        {
            var tempGuid = Guid.NewGuid();
            var bytes = tempGuid.ToByteArray();
            var time = DateTime.Now;
            bytes[3] = (byte)time.Year;
            bytes[2] = (byte)time.Month;
            bytes[1] = (byte)time.Day;
            bytes[0] = (byte)time.Hour;
            bytes[5] = (byte)time.Minute;
            bytes[4] = (byte)time.Second;
            return new Guid(bytes);
        }

        /// <summary>
        /// Database server dialects
        /// </summary>
        public enum Dialect
        {
            SQLServer,
            SQLServer2012,
            PostgreSQL,
            SQLite,
            MySQL,
            Oracle,
            DB2
        }

        public interface ITableNameResolver
        {
            string ResolveTableName(Type type);
        }

        public interface IColumnNameResolver
        {
            string ResolveColumnName(PropertyInfo propertyInfo);
        }

        public class TableNameResolver : ITableNameResolver
        {
            public virtual string ResolveTableName(Type type)
            {
                string tableName;

                if (GetDialect() == Dialect.DB2.ToString())
                {
                    tableName = type.Name;
                }
                else
                {
                    tableName = Encapsulate(type.Name);
                }

                var tableattr = type.GetCustomAttributes(true).SingleOrDefault(attr => attr.GetType().Name == typeof(TableAttribute).Name) as dynamic;
                if (tableattr != null)
                {
                    tableName = Encapsulate(tableattr.Name);
                    try
                    {
                        if (!String.IsNullOrEmpty(tableattr.Schema))
                        {
                            string schemaName = Encapsulate(tableattr.Schema);
                            tableName = String.Format("{0}.{1}", schemaName, tableName);
                        }
                    }
                    catch (Exception)
                    {
                        //Schema doesn't exist on this attribute.
                    }
                }

                return tableName;
            }
        }

        public class ColumnNameResolver : IColumnNameResolver
        {
            public virtual string ResolveColumnName(PropertyInfo propertyInfo)
            {
                string columnName;

                if (GetDialect() == Dialect.DB2.ToString())
                {
                    columnName = propertyInfo.Name;
                }
                else
                {
                    columnName = Encapsulate(propertyInfo.Name);
                }

                var columnattr = propertyInfo.GetCustomAttributes(true).SingleOrDefault(attr => attr.GetType().Name == typeof(ColumnAttribute).Name) as dynamic;
                if (columnattr != null)
                {
                    columnName = Encapsulate(columnattr.Name);
                    if (Debugger.IsAttached)
                        Trace.WriteLine(String.Format("Column name for type overridden from {0} to {1}", propertyInfo.Name, columnName));
                }
                return columnName;
            }
        }
    }
}

internal static class TypeExtension
{
    //You can't insert or update complex types. Lets filter them out.
    public static bool IsSimpleType(this Type type)
    {
        var underlyingType = Nullable.GetUnderlyingType(type);
        type = underlyingType ?? type;
        var simpleTypes = new List<Type>
                               {
                                   typeof(byte),
                                   typeof(sbyte),
                                   typeof(short),
                                   typeof(ushort),
                                   typeof(int),
                                   typeof(uint),
                                   typeof(long),
                                   typeof(ulong),
                                   typeof(float),
                                   typeof(double),
                                   typeof(decimal),
                                   typeof(bool),
                                   typeof(string),
                                   typeof(char),
                                   typeof(Guid),
                                   typeof(DateTime),
                                   typeof(DateTimeOffset),
                                   typeof(TimeSpan),
                                   typeof(byte[]),
#if NET6_0_OR_GREATER
                                   typeof(DateOnly),
                                   typeof(TimeOnly),
#endif
                               };
        return simpleTypes.Contains(type) || type.IsEnum;
    }

    //fake the funk and try to mimic EditableAttribute in System.ComponentModel.DataAnnotations
    //This allows use of the DataAnnotations property in the model and have the MoCrud engine just figure it out without a reference
    public static dynamic GetAttributeNamed(this PropertyInfo pi, string typeName)
    {
        return pi.GetCustomAttributes(false)?
            .FirstOrDefault(x => x.GetType().Name == typeName);
    }

    public static string CacheKey(this IEnumerable<PropertyInfo> props)
    {
        return string.Join(",", props.Select(p => p.DeclaringType.AssemblyQualifiedName + "." + p.Name).ToArray());
    }
}
