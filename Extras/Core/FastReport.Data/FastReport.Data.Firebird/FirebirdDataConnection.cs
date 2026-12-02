using System;
using System.Collections.Generic;
using System.Text;
using System.Data;
using System.Data.Common;
using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;
using FirebirdSql.Data.Types;
using System.Globalization;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace FastReport.Data
{
    public partial class FirebirdDataConnection : DataConnectionBase
    {
        /// <inheritdoc/>
        public override string QuoteIdentifier(string value, DbConnection connection)
        {
            return "\"" + value + "\"";
        }

        /// <inheritdoc/>
        protected override string GetConnectionStringWithLoginInfo(string userName, string password)
        {
            FbConnectionStringBuilder builder = new FbConnectionStringBuilder(ConnectionString);

            builder.UserID = userName;
            builder.Password = password;

            return builder.ToString();
        }

        /// <inheritdoc/>
        public override Type GetConnectionType()
        {
            return typeof(FbConnection);
        }

        /// <inheritdoc/>
        public override DbDataAdapter GetAdapter(string selectCommand, DbConnection connection,
            CommandParameterCollection parameters)
        {
            FbDataAdapter adapter = new FbDataAdapter(selectCommand, connection as FbConnection);
            foreach (CommandParameter p in parameters)
            {
                FbParameter parameter = adapter.SelectCommand.Parameters.Add(p.Name, (FbDbType)p.DataType, p.Size);

                // parameter direction defaults to Input in FirebirdClient; without an explicit
                // direction, procedures with output parameters fail with -104 Input parameter mismatch
                parameter.Direction = p.Direction;

                FbDbType dbType = (FbDbType)p.DataType;
                object value = p.Value;

                if (value is Variant v)
                    value = v.Type == typeof(string) ? VariantToClrType(v, dbType) : v.ToType(v.Type);
                else if (value is string str)
                    value = VariantToClrType(new Variant(str), dbType);

                parameter.Value = value ?? DBNull.Value;
            }

            return adapter;
        }

        /// <summary>
        /// Converts a string parameter value to the CLR type of the given Firebird data type.
        /// </summary>
        /// <returns>The converted value, or null if the value is empty.</returns>
        private static object VariantToClrType(Variant value, FbDbType type)
        {
            string strValue = value.ToString();

            if (type != FbDbType.Char && type != FbDbType.VarChar && type != FbDbType.Text)
                strValue = strValue.Trim();

            if (string.IsNullOrEmpty(strValue))
                return null;

            switch (type)
            {
                case FbDbType.BigInt:
                    {
                        long val = 0;
                        long.TryParse(strValue, out val);
                        return val;
                    }
                case FbDbType.Boolean:
                    {
                        bool val = false;
                        if (!bool.TryParse(strValue, out val))
                        {
                            // bool.TryParse only understands true/false; Firebird also accepts 1/0,
                            // so "1" is mapped to true explicitly
                            val = strValue == "1";
                        }
                        return val;
                    }
                case FbDbType.Char:
                case FbDbType.VarChar:
                case FbDbType.Text:
                    return strValue;
                case FbDbType.Date:
                case FbDbType.TimeStamp:
                case FbDbType.TimeStampTZ:
                case FbDbType.TimeStampTZEx:
                    {
                        DateTime val = DateTime.MinValue;

                        if (!DateTime.TryParse(strValue, out val))
                            DateTime.TryParse(strValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out val);

                        if (type == FbDbType.TimeStampTZ || type == FbDbType.TimeStampTZEx)
                            return new FbZonedDateTime(DateTime.SpecifyKind(val, DateTimeKind.Utc), "UTC");

                        return val;
                    }
                case FbDbType.Time:
                case FbDbType.TimeTZ:
                case FbDbType.TimeTZEx:
                    {
                        TimeSpan val = TimeSpan.Zero;

                        if (!TimeSpan.TryParse(strValue, out val) && strValue.IndexOf('.') >= 0 && strValue.IndexOf(':') < 0)
                            TimeSpan.TryParse(strValue.Replace('.', ':'), out val);

                        if (type == FbDbType.TimeTZ || type == FbDbType.TimeTZEx)
                            return new FbZonedTime(val, "UTC");

                        return val;
                    }
                case FbDbType.Decimal:
                case FbDbType.Numeric:
                    {
                        decimal val = 0;
                        if (!decimal.TryParse(strValue, NumberStyles.Number, CultureInfo.CurrentCulture, out val))
                            decimal.TryParse(strValue, NumberStyles.Number, CultureInfo.InvariantCulture, out val);
                        return val;
                    }
                case FbDbType.Double:
                    {
                        double val = 0;
                        if (!double.TryParse(strValue, NumberStyles.Number, CultureInfo.CurrentCulture, out val))
                            double.TryParse(strValue, NumberStyles.Number, CultureInfo.InvariantCulture, out val);
                        return val;
                    }
                case FbDbType.Float:
                    {
                        float val = 0;
                        if (!float.TryParse(strValue, NumberStyles.Number, CultureInfo.CurrentCulture, out val))
                            float.TryParse(strValue, NumberStyles.Number, CultureInfo.InvariantCulture, out val);
                        return val;
                    }
                case FbDbType.Guid:
                    {
                        Guid val = Guid.Empty;
                        Guid.TryParse(strValue, out val);
                        return val;
                    }
                case FbDbType.Dec16:
                case FbDbType.Dec34:
                    {
                        // DECFLOAT in FirebirdClient (FbDecFloat) is a (coefficient, exponent) pair:
                        // value = coefficient × 10^exponent; decimal lacks precision (28-29 vs 34 digits)
                        FbDecFloat? val = TryToDecFloat(strValue) ?? new FbDecFloat(0);

                        // coefficients wider than Int64 are silently truncated during encoding
                        if (type == FbDbType.Dec16)
                            val = RoundDecFloat(val.Value, 16);

                        return val;
                    }
                case FbDbType.Integer:
                    {
                        int val = 0;
                        int.TryParse(strValue, out val);
                        return val;
                    }
                case FbDbType.SmallInt:
                    {
                        short val = 0;
                        short.TryParse(strValue, out val);
                        return val;
                    }
                case FbDbType.Int128:
                    {
                        BigInteger val = BigInteger.Zero;
                        BigInteger.TryParse(strValue, out val);
                        return val;
                    }
                case FbDbType.Binary:
                    return Encoding.UTF8.GetBytes(strValue);
                case FbDbType.Array:
                    throw new NotImplementedException();
                default:
                    return strValue;
            }
        }

        /// <summary>
        /// Parses a string into an FbDecFloat value (coefficient and exponent).
        /// Supports '.' or ',' as the decimal point and e-notation.
        /// </summary>
        /// <returns>The parsed value, or null if the string cannot be parsed.</returns>
        private static FbDecFloat? TryToDecFloat(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            string s = value.Trim();

            if (!s.Contains(".") && s.Contains(","))
                s = s.Replace(',', '.');

            int exp = 0;

            int e = s.IndexOfAny(new char[] { 'e', 'E' });
            if (e >= 0)
            {
                if (!int.TryParse(s.Substring(e + 1), out int parsedExp))
                    return null;
                exp = parsedExp;
                s = s.Substring(0, e);
            }

            int dot = s.IndexOf('.');
            if (dot >= 0)
            {
                exp += dot - s.Length + 1;
                s = s.Remove(dot, 1);
            }

            if (!BigInteger.TryParse(s, NumberStyles.AllowLeadingSign,
                                        CultureInfo.InvariantCulture,
                                        out BigInteger coefficient))
                return null;

            return new FbDecFloat(coefficient, exp);
        }

        /// <summary>
        /// Rounds an FbDecFloat value to the given number of significant digits.
        /// Needed for DECFLOAT(16) parameters: FirebirdClient silently truncates
        /// coefficients wider than Int64, so the value is rounded beforehand.
        /// </summary>
        private static FbDecFloat RoundDecFloat(FbDecFloat value, int significantDigits)
        {
            BigInteger coef = value.Coefficient;
            int exp = value.Exponent;
            if (coef == BigInteger.Zero)
                return value;

            int extra = BigInteger.Abs(coef).ToString().Length - significantDigits;
            if (extra <= 0)
                return value;

            BigInteger pow10 = BigInteger.Pow(10, extra);
            BigInteger half = pow10 / 2;

            coef = (coef.Sign >= 0 ? coef + half : coef - half) / pow10;
            exp += extra;

            if (BigInteger.Abs(coef).ToString().Length > significantDigits)
            {
                coef /= 10;
                exp += 1;
            }

            return new FbDecFloat(coef, exp);
        }

        /// <inheritdoc/>
        public override Type GetParameterType()
        {
            return typeof(FbDbType);
        }

        /// <inheritdoc/>
        public override string[] GetProcedureNames()
        {
            DbConnection connection = GetConnection();
            try
            {
                OpenConnection(connection);

                DataTable schema = ExecuteSelect(GetProcedureNamesQuery(connection), connection);
                return GetProcedureNamesShared(schema);
            }
            finally
            {
                DisposeConnection(connection);
            }
        }

        /// <inheritdoc/>
        public override async Task<string[]> GetProcedureNamesAsync(CancellationToken cancellationToken = default)
        {
            DbConnection connection = GetConnection();
            try
            {
                await OpenConnectionAsync(connection, cancellationToken);

                DataTable schema = await ExecuteSelectAsync(GetProcedureNamesQuery(connection), connection, cancellationToken);
                return GetProcedureNamesShared(schema);
            }
            finally
            {
                await DisposeConnectionAsync(connection);
            }
        }

        /// <summary>
        /// Gets the SQL query that lists stored procedure names.
        /// RDB$PACKAGE_NAME is selected only on Firebird 3.0 and later.
        /// </summary>
        private static string GetProcedureNamesQuery(DbConnection connection)
        {
            Version serverVersion = FbServerProperties.ParseServerVersion((connection as FbConnection).ServerVersion);

            return (serverVersion == null || serverVersion.Major >= 3)
                ? "SELECT TRIM(RDB$PROCEDURE_NAME) AS PROCEDURE_NAME, TRIM(RDB$PACKAGE_NAME) AS PACKAGE_NAME FROM RDB$PROCEDURES WHERE RDB$SYSTEM_FLAG = 0 AND RDB$PROCEDURE_TYPE = 1"
                : "SELECT TRIM(RDB$PROCEDURE_NAME) AS PROCEDURE_NAME, NULL AS PACKAGE_NAME FROM RDB$PROCEDURES WHERE RDB$SYSTEM_FLAG = 0 AND RDB$PROCEDURE_TYPE = 1";
        }

        /// <summary>
        /// Executes a SELECT query and loads the result into a DataTable.
        /// </summary>
        /// <returns>The result table, or null if the query returns no rows.</returns>
        private DataTable ExecuteSelect(string selectCommand, DbConnection connection)
        {
            using (var command = new FbCommand(selectCommand, connection as FbConnection))
            using (var reader = command.ExecuteReader())
            {
                var table = new DataTable();
                table.Load(reader);

                return table.Rows.Count > 0 ? table : null;
            }
        }

        /// <summary>
        /// Asynchronous version of <see cref="ExecuteSelect"/>.
        /// </summary>
        /// <returns>The result table, or null if the query returns no rows.</returns>
        private async Task<DataTable> ExecuteSelectAsync(string selectCommand, DbConnection connection, CancellationToken cancellationToken)
        {
            using (var command = new FbCommand(selectCommand, connection as FbConnection))
            using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                var table = new DataTable();
                table.Load(reader);

                return table.Rows.Count > 0 ? table : null;
            }
        }

        /// <summary>
        /// Extracts procedure names from the catalog result.
        /// Packaged procedures are shown as PACKAGE_NAME.PROCEDURE_NAME.
        /// </summary>
        private static string[] GetProcedureNamesShared(DataTable schema)
        {
            List<string> list = new List<string>();
            if (schema != null)
            {
                foreach (DataRow row in schema.Rows)
                {
                    string name = row["PROCEDURE_NAME"].ToString();
                    if (row["PACKAGE_NAME"] != DBNull.Value && !string.IsNullOrWhiteSpace(row["PACKAGE_NAME"].ToString()))
                        name = row["PACKAGE_NAME"].ToString() + "." + name;

                    list.Add(name);
                }
            }
            return list.ToArray();
        }

        /// <inheritdoc/>
        public override TableDataSource CreateProcedure(string tableName)
        {
            string procName = SplitProcedureName(tableName, out string packageName);
            DataTable schema = GetSchema("ProcedureParameters", new string[] { null, null, procName });
            return CreateProcedureShared(tableName, schema, packageName);
        }

        /// <inheritdoc/>
        public override async Task<TableDataSource> CreateProcedureAsync(string tableName, CancellationToken cancellationToken = default)
        {
            string procName = SplitProcedureName(tableName, out string packageName);
            DataTable schema = await GetSchemaAsync("ProcedureParameters", new string[] { null, null, procName }, cancellationToken);
            return CreateProcedureShared(tableName, schema, packageName);
        }

        /// <summary>
        /// Splits a procedure name into the package name and the procedure name.
        /// </summary>
        private static string SplitProcedureName(string tableName, out string packageName)
        {
            int index = tableName.IndexOf('.');
            if (index > 0)
            {
                packageName = tableName.Substring(0, index);
                return tableName.Substring(index + 1);
            }
            packageName = null;
            return tableName;
        }

        /// <summary>
        /// Creates a procedure data source from the procedure parameters catalog.
        /// </summary>
        private static ProcedureDataSource CreateProcedureShared(string tableName, DataTable schema, string packageName)
        {
            ProcedureDataSource table = new ProcedureDataSource();
            table.Enabled = true;
            // quoting is required: the server uppercases unquoted identifiers,
            // so lowercase procedure names fail with -204 Procedure unknown
            table.SelectCommand = tableName.IndexOf('.') > 0
                ? "\"" + tableName.Replace(".", "\".\"") + "\""   // PKG.PROC -> "PKG"."PROC"
                : "\"" + tableName + "\"";                        // proc     -> "proc"

            if (string.IsNullOrEmpty(packageName))
                packageName = null;

            if (schema != null)
            {
                foreach (DataRow row in schema.Rows)
                {
                    // procedure with the same name may exist in a package: keep only the requested one
                    string rowPackage = row["PACKAGE_NAME"] == DBNull.Value ? null : row["PACKAGE_NAME"].ToString().Trim();

                    if (string.IsNullOrEmpty(rowPackage)) 
                        rowPackage = null;

                    if (!String.Equals(rowPackage, packageName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Input = 1, Output = 2
                    ParameterDirection direction = (ParameterDirection)Convert.ToInt32(row["PARAMETER_DIRECTION"]);

                    if (direction == ParameterDirection.Output)
                        continue;

                    table.Parameters.Add(new ProcedureParameter()
                    {
                        Name = row["PARAMETER_NAME"].ToString(),
                        DataType = (int)MapTypes(row),
                        Direction = direction
                    });
                }
            }

            return table;
        }

        /// <summary>
        /// Maps the PARAMETER_DATA_TYPE value (a lowercase SQL type name produced by
        /// TypeHelper.GetDataTypeName in Common/TypeHelper.cs of the FirebirdClient
        /// source) to the corresponding FbDbType.
        /// </summary>
        private static FbDbType MapTypes(DataRow row)
        {
            string typeName = row["PARAMETER_DATA_TYPE"].ToString().Trim().ToLowerInvariant();

            switch (typeName)
            {
                case "array": return FbDbType.Array;
                case "bigint": return FbDbType.BigInt;
                case "blob": return FbDbType.Binary;
                case "boolean": return FbDbType.Boolean;
                case "char":
                case "varchar":
                    // CHAR(16) OCTETS / VARCHAR(16) OCTETS is the Firebird representation of GUID
                    if (row["PARAMETER_SIZE"] != DBNull.Value && Convert.ToInt32(row["PARAMETER_SIZE"]) == 16
                        && row["CHARACTER_SET_NAME"] != DBNull.Value
                        && String.Equals(row["CHARACTER_SET_NAME"].ToString(), "OCTETS", StringComparison.OrdinalIgnoreCase))
                        return FbDbType.Guid;
                    return typeName == "char" ? FbDbType.Char : FbDbType.VarChar;
                case "date": return FbDbType.Date;
                case "decimal": return FbDbType.Decimal;
                case "double precision": return FbDbType.Double;
                case "float": return FbDbType.Float;
                case "integer": return FbDbType.Integer;
                case "numeric": return FbDbType.Numeric;
                case "smallint": return FbDbType.SmallInt;
                case "blob sub_type 1": return FbDbType.Text;
                case "time": return FbDbType.Time;
                case "timestamp": return FbDbType.TimeStamp;
                case "timestamp with time zone": return FbDbType.TimeStampTZ;
                case "time with time zone": return FbDbType.TimeTZ;
                case "decfloat":
                    // DECFLOAT(16) and DECFLOAT(34) share the type name "decfloat" (FIELD_TYPE is removed from the result),
                    // so they are distinguished by PARAMETER_SIZE (rdb$field_length):
                    // 8 = DECFLOAT(16), 16 = DECFLOAT(34); unknown - the wider Dec34
                    return row["PARAMETER_SIZE"] != DBNull.Value && Convert.ToInt32(row["PARAMETER_SIZE"]) == 8
                        ? FbDbType.Dec16
                        : FbDbType.Dec34;
                case "int128": return FbDbType.Int128;
                default: return FbDbType.VarChar;
            }
        }

        public FirebirdDataConnection()
        {
            CanContainProcedures = true;
        }
    }
}
