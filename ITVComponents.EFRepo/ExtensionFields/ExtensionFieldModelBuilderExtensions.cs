using System;
using System.Collections.Generic;
using System.Data;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using ITVComponents.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace ITVComponents.EFRepo.ExtensionFields
{
    /// <summary>
    /// Registers the SQL translations of <see cref="ExtensionFieldFunctions"/>. Call it in <c>OnModelCreating</c>:
    /// <c>modelBuilder.UseExtensionFieldFunctions(Database.ProviderName);</c>
    /// </summary>
    /// <remarks>
    /// Functions are no part of the schema: migrations and model snapshots do not change. For a provider without
    /// translation (InMemory and others) nothing is registered, the functions then run in memory where EF allows it.
    /// </remarks>
    public static class ExtensionFieldModelBuilderExtensions
    {
        /// <summary>The provider name of SQL Server.</summary>
        public const string SqlServerProvider = "Microsoft.EntityFrameworkCore.SqlServer";

        /// <summary>The provider name of PostgreSQL (Npgsql).</summary>
        public const string PostgreSqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

        private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.CultureInvariant);

        /// <summary>Registers the translations for the provider of the given context.</summary>
        /// <param name="modelBuilder">the model builder</param>
        /// <param name="context">the context being built</param>
        /// <returns>the model builder</returns>
        public static ModelBuilder UseExtensionFieldFunctions(this ModelBuilder modelBuilder, DbContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return UseExtensionFieldFunctions(modelBuilder, context.Database.ProviderName);
        }

        /// <summary>Registers the translations for a provider.</summary>
        /// <param name="modelBuilder">the model builder</param>
        /// <param name="providerName">the provider, as <c>Database.ProviderName</c> gives it</param>
        /// <returns>the model builder</returns>
        public static ModelBuilder UseExtensionFieldFunctions(this ModelBuilder modelBuilder, string providerName)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            IDialect dialect = providerName switch
            {
                SqlServerProvider => new SqlServerDialect(),
                PostgreSqlProvider => new PostgreSqlDialect(),
                _ => null
            };

            if (dialect == null)
            {
                LogEnvironment.LogDebugEvent($"Extension field functions are not translated for the provider '{providerName}'; they run in memory where EF allows it.",
                    providerName == "Microsoft.EntityFrameworkCore.InMemory" ? LogSeverity.Report : LogSeverity.Warning);
                return modelBuilder;
            }

            Register(modelBuilder, nameof(ExtensionFieldFunctions.Text), args => dialect.Text(args[0], args[1]));
            Register(modelBuilder, nameof(ExtensionFieldFunctions.Number), args => dialect.Number(dialect.Text(args[0], args[1])));
            Register(modelBuilder, nameof(ExtensionFieldFunctions.Boolean), args => dialect.Boolean(dialect.Text(args[0], args[1])));
            Register(modelBuilder, nameof(ExtensionFieldFunctions.Date), args => dialect.Date(dialect.Text(args[0], args[1])));
            Register(modelBuilder, nameof(ExtensionFieldFunctions.HasChoice), args => dialect.HasChoice(dialect.Text(args[0], args[1]), args[2]));
            Register(modelBuilder, nameof(ExtensionFieldFunctions.ValuesText), args => dialect.ValuesText(args[0]));
            return modelBuilder;
        }

        private static void Register(ModelBuilder modelBuilder, string name, Func<IReadOnlyList<SqlExpression>, SqlExpression> translation)
        {
            var method = typeof(ExtensionFieldFunctions).GetMethod(name, BindingFlags.Public | BindingFlags.Static)
                         ?? throw new InvalidOperationException($"ExtensionFieldFunctions.{name} not found.");
            modelBuilder.HasDbFunction(method).HasTranslation(translation);
        }

        /// <summary>A field name given as constant must be a valid name: it ends up in a JSON path.</summary>
        private static string ConstantName(SqlExpression name)
        {
            if (name is SqlConstantExpression { Value: string text })
            {
                if (!FieldName.IsMatch(text))
                {
                    throw new InvalidOperationException($"'{text}' is no valid extension field name (a letter followed by up to 39 letters, digits or _).");
                }

                return text;
            }

            return null;
        }

        private static SqlFunctionExpression Function(string name, SqlExpression[] arguments, Type type, RelationalTypeMapping mapping)
            => new(name, arguments, true, new bool[arguments.Length], type, mapping);

        private static SqlExpression When(SqlExpression test, SqlExpression result)
            => new CaseExpression(new[] { new CaseWhenClause(test, result) }, null);

        private interface IDialect
        {
            SqlExpression Text(SqlExpression json, SqlExpression name);

            SqlExpression Number(SqlExpression text);

            SqlExpression Boolean(SqlExpression text);

            SqlExpression Date(SqlExpression text);

            SqlExpression HasChoice(SqlExpression text, SqlExpression value);

            SqlExpression ValuesText(SqlExpression json);
        }

        private sealed class PostgreSqlDialect : IDialect
        {
            private static readonly RelationalTypeMapping TextMapping = new StringTypeMapping("text", DbType.String);
            private static readonly RelationalTypeMapping JsonbMapping = new StringTypeMapping("jsonb", DbType.String);
            private static readonly RelationalTypeMapping NumericMapping = new DecimalTypeMapping("numeric");
            private static readonly RelationalTypeMapping BoolMapping = new BoolTypeMapping("boolean");
            private static readonly RelationalTypeMapping TimestampMapping = new DateTimeTypeMapping("timestamp without time zone");

            public SqlExpression Text(SqlExpression json, SqlExpression name)
            {
                ConstantName(name);
                return Function("jsonb_extract_path_text", new SqlExpression[] { AsJsonb(json), name }, typeof(string), TextMapping);
            }

            public SqlExpression Number(SqlExpression text) => Checked(text, "numeric", typeof(decimal), NumericMapping);

            public SqlExpression Boolean(SqlExpression text) => Checked(text, "boolean", typeof(bool), BoolMapping);

            public SqlExpression Date(SqlExpression text) => Checked(text, "timestamp", typeof(DateTime), TimestampMapping);

            public SqlExpression HasChoice(SqlExpression text, SqlExpression value)
            {
                var exists = Function("jsonb_exists", new SqlExpression[] { Checked(text, "jsonb", typeof(string), JsonbMapping), value }, typeof(bool), BoolMapping);
                return new SqlFunctionExpression("COALESCE", new SqlExpression[] { exists, new SqlFragmentExpression("FALSE") }, false,
                    new[] { false, false }, typeof(bool), BoolMapping);
            }

            public SqlExpression ValuesText(SqlExpression json)
            {
                var values = Function("jsonb_path_query_array", new SqlExpression[] { AsJsonb(json), new SqlConstantExpression("$.*", typeof(string), TextMapping) },
                    typeof(string), JsonbMapping);
                return new SqlUnaryExpression(ExpressionType.Convert, values, typeof(string), TextMapping);
            }

            /// <summary>
            /// A jsonb column as it is; a json column cast; a text column cast only when it holds valid JSON, so one broken
            /// row reads as "no values" instead of failing the query.
            /// </summary>
            private static SqlExpression AsJsonb(SqlExpression json)
            {
                var storeType = json.TypeMapping?.StoreType?.ToLowerInvariant();
                if (storeType == "jsonb")
                {
                    return json;
                }

                if (storeType == "json")
                {
                    return new SqlUnaryExpression(ExpressionType.Convert, json, typeof(string), JsonbMapping);
                }

                return Checked(json, "jsonb", typeof(string), JsonbMapping);
            }

            /// <summary><c>CASE WHEN pg_input_is_valid(text, 'type') THEN text::type END</c>.</summary>
            private static SqlExpression Checked(SqlExpression text, string pgType, Type type, RelationalTypeMapping mapping)
            {
                var valid = Function("pg_input_is_valid", new SqlExpression[] { text, new SqlConstantExpression(pgType, typeof(string), TextMapping) }, typeof(bool), BoolMapping);
                return When(valid, new SqlUnaryExpression(ExpressionType.Convert, text, type, mapping));
            }
        }

        private sealed class SqlServerDialect : IDialect
        {
            private static readonly RelationalTypeMapping TextMapping = new StringTypeMapping("nvarchar(max)", DbType.String, true);
            private static readonly RelationalTypeMapping IntMapping = new IntTypeMapping("int");
            private static readonly RelationalTypeMapping DecimalMapping = new DecimalTypeMapping("decimal(38,10)");
            private static readonly RelationalTypeMapping BitMapping = new SqlServerBitMapping();
            private static readonly RelationalTypeMapping DateTimeMapping = new DateTimeTypeMapping("datetime2");

            public SqlExpression Text(SqlExpression json, SqlExpression name)
            {
                var constant = ConstantName(name);
                SqlExpression path = constant != null
                    ? new SqlConstantExpression($"$.\"{constant}\"", typeof(string), TextMapping)
                    : Function("CONCAT", new SqlExpression[] { Literal("$.\""), name, Literal("\"") }, typeof(string), TextMapping);
                // JSON_VALUE fails on a text that is no JSON, even in lax mode: one broken row would fail the query.
                var isJson = new SqlBinaryExpression(ExpressionType.Equal, Function("ISJSON", new SqlExpression[] { json }, typeof(int), IntMapping),
                    new SqlConstantExpression(1, typeof(int), IntMapping), typeof(bool), BitMapping);
                return When(isJson, Function("JSON_VALUE", new SqlExpression[] { json, path }, typeof(string), TextMapping));
            }

            public SqlExpression Number(SqlExpression text)
                => Function("TRY_CONVERT", new SqlExpression[] { new SqlFragmentExpression("decimal(38,10)"), text }, typeof(decimal), DecimalMapping);

            public SqlExpression Boolean(SqlExpression text)
                => Function("TRY_CONVERT", new SqlExpression[] { new SqlFragmentExpression("bit"), text }, typeof(bool), BitMapping);

            public SqlExpression Date(SqlExpression text)
                => Function("TRY_CONVERT", new SqlExpression[] { new SqlFragmentExpression("datetime2"), text, new SqlConstantExpression(126, typeof(int), IntMapping) },
                    typeof(DateTime), DateTimeMapping);

            public SqlExpression HasChoice(SqlExpression text, SqlExpression value)
            {
                // the list is JSON text: look for the choice as JSON string, escaped the way the list escapes it
                var escaped = Function("REPLACE", new SqlExpression[] { Function("REPLACE", new[] { value, Literal("\\"), Literal("\\\\") }, typeof(string), TextMapping), Literal("\""), Literal("\\\"") },
                    typeof(string), TextMapping);
                var needle = Function("CONCAT", new SqlExpression[] { Literal("\""), escaped, Literal("\"") }, typeof(string), TextMapping);
                return new SqlBinaryExpression(ExpressionType.GreaterThan, Function("CHARINDEX", new SqlExpression[] { needle, text }, typeof(int), IntMapping),
                    new SqlConstantExpression(0, typeof(int), IntMapping), typeof(bool), BitMapping);
            }

            public SqlExpression ValuesText(SqlExpression json)
                => throw new InvalidOperationException("ExtensionFieldFunctions.ValuesText is translated for PostgreSQL only; on SQL Server search single fields with ExtensionFieldFunctions.Text.");

            private static SqlConstantExpression Literal(string text) => new(text, typeof(string), TextMapping);
        }

        /// <summary>
        /// bit with literals SQL Server reads as bit: a predicate in a projection becomes <c>CASE WHEN ... THEN 1 ELSE 0</c>
        /// with this mapping's literals, and a plain <c>1</c> comes back as int, which the reader refuses as bool.
        /// </summary>
        private sealed class SqlServerBitMapping : BoolTypeMapping
        {
            public SqlServerBitMapping() : base("bit", System.Data.DbType.Boolean)
            {
            }

            private SqlServerBitMapping(RelationalTypeMappingParameters parameters) : base(parameters)
            {
            }

            protected override RelationalTypeMapping Clone(RelationalTypeMappingParameters parameters) => new SqlServerBitMapping(parameters);

            protected override string GenerateNonNullSqlLiteral(object value) => (bool)value ? "CAST(1 AS bit)" : "CAST(0 AS bit)";
        }
    }
}
