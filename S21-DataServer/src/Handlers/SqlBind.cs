using System.Data;
using System.Data.Common;
using System.Data.Odbc;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 参数化写腿的统一绑定助手。
///
/// 原版每条语句都按 <c>SQL_C_*</c> 显式声明绑定型；我方两处 <c>params object[]</c> 助手原先按
/// C# 运行型「猜」型，其中 <c>byte[]</c> 会落到 <c>OdbcType.VarChar</c>（= <c>SQL_C_CHAR</c>）支
/// ⇒ 真库上 <c>ExecuteNonQuery</c> 当场 <c>InvalidCastException</c>，被 handler 方法级 catch 收成
/// WARN，表现为**整条写腿静默不执行**（同 D-5 根因）。这里把映射收成一处，并且**不支持的型当场抛**
/// ——宁可 bind 时炸，也不退回「默认当文本」的静默形状。
/// </summary>
internal static class SqlBind
{
    /// <summary>值 → 参数。分支集 = 现存调用点实际下发的型 + <c>byte[]</c>（要堵的那条静默支）。</summary>
    public static OdbcParameter Parameter(string name, object? value) => value switch
    {
        null or DBNull => new OdbcParameter(name, OdbcType.VarChar) { Value = DBNull.Value },
        byte[] b => new OdbcParameter(name, OdbcType.VarBinary, b.Length) { Value = b },
        string => new OdbcParameter(name, OdbcType.VarChar) { Value = value },
        int => new OdbcParameter(name, OdbcType.Int) { Value = value },
        ushort => new OdbcParameter(name, OdbcType.Int) { Value = value },
        byte => new OdbcParameter(name, OdbcType.TinyInt) { Value = value },
        _ => throw new ArgumentException(
            $"SqlBind 不支持绑定型 {value!.GetType().Name}：请显式加分支，不得静默落到文本支（D-5 形状）", nameof(value)),
    };

    /// <summary>
    /// 顺序执行一条参数化语句。<paramref name="ct"/> 走 <c>ExecuteNonQueryAsync</c> 形参，
    /// 不得混进参数数组（旧缺陷：多绑一个不可映射的 CT ⇒ 全支静默 WARN）。
    /// </summary>
    public static async Task<int> ExecuteNonQueryAsync(
        IDbConnection conn, CancellationToken ct, string sql, params object?[] args)
    {
        // 先绑定再打 SQL：绑定型不在登记表内时在 bind 阶段就挡住，不往库里发一条注定错型的语句。
        var parameters = new OdbcParameter[args.Length];
        for (int i = 0; i < args.Length; i++) parameters[i] = Parameter("@p" + i, args[i]);

        using var cmd = (DbCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.Add(p);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
