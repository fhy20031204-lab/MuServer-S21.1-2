using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using MuServer.DataServer.Repositories;

namespace MuServer.DataServer;

/// <summary>自检专用脚本数据库：运行生产 handler 的命令/参数/失败路径，不连接真实 SQL。</summary>
internal sealed class CrossServerTestDb : IDbConnectionFactory
{
    internal sealed record Call(string Kind, string Sql, object?[] Values, bool InTransaction);
    private readonly Func<Call, object?> _execute;
    public List<Call> Calls { get; } = new();
    public int OpenCount { get; private set; }
    public int TransactionsBegun { get; private set; }
    public int TransactionsCommitted { get; private set; }
    public int TransactionsRolledBack { get; private set; }
    public string ConnectionString => "self-test://scripted";
    public bool IsAvailable => true;

    public CrossServerTestDb(Func<Call, object?> execute) => _execute = execute;
    public IDbConnection Create() { OpenCount++; return new Connection(this); }

    private object? Execute(string kind, Command command)
    {
        var call = new Call(kind, command.CommandText,
            command.Parameters.Cast<DbParameter>().Select(p => p.Value).ToArray(), command.Transaction is not null);
        Calls.Add(call);
        return _execute(call);
    }

    private sealed class Connection(CrossServerTestDb owner) : DbConnection
    {
        [AllowNull] public override string ConnectionString { get; set; } = "self-test://scripted";
        public override string Database => "test";
        public override string DataSource => "test";
        public override string ServerVersion => "test";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            owner.TransactionsBegun++;
            return new Transaction(owner, this, isolationLevel);
        }
        protected override DbCommand CreateDbCommand() => new Command(owner) { Connection = this };
    }

    private sealed class Transaction(CrossServerTestDb owner, DbConnection connection, IsolationLevel isolation) : DbTransaction
    {
        private bool _finished;
        public override IsolationLevel IsolationLevel => isolation;
        protected override DbConnection DbConnection => connection;
        public override void Commit() { if (_finished) throw new InvalidOperationException(); _finished = true; owner.TransactionsCommitted++; }
        public override void Rollback() { if (_finished) throw new InvalidOperationException(); _finished = true; owner.TransactionsRolledBack++; }
        protected override void Dispose(bool disposing) { if (disposing && !_finished) Rollback(); base.Dispose(disposing); }
    }

    private sealed class Command(CrossServerTestDb owner) : DbCommand
    {
        private readonly Parameters _parameters = new();
        [AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => _parameters;
        public override void Cancel() { }
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => new System.Data.Odbc.OdbcParameter();
        public override object? ExecuteScalar() => owner.Execute("scalar", this);
        public override int ExecuteNonQuery() => Convert.ToInt32(owner.Execute("nonquery", this));
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => owner.Execute("reader", this) switch
        {
            DataTable table => table.CreateDataReader(),
            DbDataReader reader => reader,
            _ => throw new InvalidOperationException("Script must return a DataTable or DbDataReader")
        };
    }

    private sealed class Parameters : DbParameterCollection
    {
        private readonly List<DbParameter> _items = new();
        public override int Count => _items.Count;
        public override object SyncRoot => ((ICollection)_items).SyncRoot;
        public override int Add(object value) { _items.Add((DbParameter)value); return _items.Count - 1; }
        public override void AddRange(Array values) { foreach (object value in values) Add(value); }
        public override void Clear() => _items.Clear();
        public override bool Contains(object value) => _items.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => _items.GetEnumerator();
        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _items.RemoveAt(index);
        public override void RemoveAt(string parameterName) => RemoveAt(IndexOf(parameterName));
        protected override DbParameter GetParameter(int index) => _items[index];
        protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
        protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
    }
}
