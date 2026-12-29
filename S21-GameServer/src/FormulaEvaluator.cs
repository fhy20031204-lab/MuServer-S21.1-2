using System.Globalization;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// 原版公式求值器（<c>sub_140308EB0</c> → <c>sub_140309530</c> 中缀转后缀 → <c>sub_140308F70</c> 后缀求值）
/// 的逐条复刻。
///
/// <para><b>管线</b>：格式串先经 <c>vsprintf_s</c> 用实参替换 <c>%d</c>/<c>%f</c> 得到一条**算术表达式**，
/// 再做括号配平检查，然后 shunting-yard 转后缀、后缀求值。</para>
///
/// <para><b>一手取证的语义（勿凭常识改写）</b>：</para>
/// <list type="bullet">
/// <item>优先级（<c>sub_140309180</c>）：<c>^</c>=3 · <c>* /</c>=2 · <c>+ -</c>=1 · <c>(</c>=0 · 其它=100。</item>
/// <item><b>全部左结合</b>（弹栈判据是 <c>prec(栈顶) ≥ prec(当前)</c>）——<c>^</c> 也是，<b>不是</b>右结合。</item>
/// <item>运算符只有 <c>^ * / + -</c>（串 <c>"^*/+-"</c>）。<c>^</c> 走 <c>pow(X, Y)</c>。</item>
/// <item><b>除法：<c>Y == 0</c> ⇒ 结果 0.0</b>（<c>sub_140308F70</c> 显式分支，不是 NaN/Inf）。</item>
/// <item><b>操作数不足 ⇒ 缺失的一方按 0.0</b>（常量 <c>qword_14083FA30</c> 实测 = <c>0.0</c>）。
///   副作用：<c>(-5)</c> 这种一元负号会退化成 <c>0 - 5 = -5</c>，恰好正确 —— 原版没有一元运算符。</item>
/// <item><b>括号不配平 ⇒ 返回 <c>-100.0</c></b>（<c>qword_14083FA40</c> 实测 = <c>0xC059000000000000</c>）
///   并打日志 <c>"Incorrect parentheses in the formula : Formula - %s"</c>。</item>
/// <item>记录 <c>+0 == -1</c> 或 <c>index &gt; 399</c> ⇒ 返回 <c>0.0</c>（另有专属日志）。</item>
/// </list>
///
/// <para>⚠ <b>登记偏差</b>：原版对「格式串占位符多于实参」是**读未初始化的 varargs**（UB）；
/// 本实装把缺失实参按 <c>0.0</c> 处理并计数，不做 UB 复刻。</para>
/// </summary>
internal static class FormulaEvaluator
{
    /// <summary>除零结果（原版显式分支）。</summary>
    public const double DivByZero = 0.0;

    /// <summary>括号不配平的返回值（<c>qword_14083FA40</c> 实测 = <c>-100.0</c>）。</summary>
    public const double ParenError = -100.0;

    /// <summary>操作数缺失时的填充值（<c>qword_14083FA30</c> 实测 = <c>0.0</c>）。</summary>
    public const double EmptyOperand = 0.0;

    /// <summary>
    /// 完整管线：格式串 + 实参 → double。
    /// <paramref name="missingArgs"/> = 占位符多于实参的个数（登记用）。
    /// </summary>
    public static double Evaluate(
        string format,
        IReadOnlyList<double> args,
        out int missingArgs,
        out bool parenError)
    {
        string expression = Substitute(format, args, out missingArgs);
        return EvaluateExpression(expression, out parenError);
    }

    /// <summary>复刻 <c>vsprintf_s</c> 的占位符替换：<c>%d</c> 取整十进制 · <c>%f</c> 六位小数（printf 默认）。</summary>
    internal static string Substitute(string format, IReadOnlyList<double> args, out int missingArgs)
    {
        missingArgs = 0;
        var builder = new StringBuilder(format.Length + 32);
        int argIndex = 0;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c != '%' || i + 1 >= format.Length)
            {
                builder.Append(c);
                continue;
            }

            char spec = format[i + 1];
            if (spec == '%')
            {
                builder.Append('%');
                i++;
                continue;
            }

            if (spec is 'd' or 'i' or 'u' or 'f' or 'F' or 'g' or 'G')
            {
                double arg = argIndex < args.Count ? args[argIndex] : EmptyOperand;
                if (argIndex >= args.Count)
                {
                    missingArgs++;
                }

                argIndex++;
                if (spec is 'd' or 'i' or 'u')
                {
                    builder.Append(((long)Math.Truncate(arg)).ToString(CultureInfo.InvariantCulture));
                }
                else if (spec is 'f' or 'F')
                {
                    // printf 默认精度 6 —— 原版走 vsprintf_s，这里必须逐字对齐
                    builder.Append(arg.ToString("F6", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(arg.ToString("G6", CultureInfo.InvariantCulture));
                }

                i++;
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>括号配平 + 中缀转后缀（<c>sub_140309530</c>）+ 后缀求值（<c>sub_140308F70</c>）。</summary>
    internal static double EvaluateExpression(string expression, out bool parenError)
    {
        parenError = false;
        int depth = 0;
        foreach (char c in expression)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
        }

        if (depth != 0)
        {
            parenError = true;
            return ParenError;
        }

        List<string> rpn = ToPostfix(expression);
        return EvaluatePostfix(rpn);
    }

    /// <summary>复刻 <c>sub_140309530</c>：数字以「数字或 <c>.</c>」连续取，运算符只有 <c>^ * / + -</c>。</summary>
    internal static List<string> ToPostfix(string expression)
    {
        var output = new List<string>();
        var stack = new List<char>();
        for (int i = 0; i < expression.Length; i++)
        {
            char c = expression[i];
            if (char.IsAsciiDigit(c))
            {
                int start = i;
                while (i < expression.Length && (char.IsAsciiDigit(expression[i]) || expression[i] == '.'))
                {
                    i++;
                }

                output.Add(expression[start..i]);
                i--;
                continue;
            }

            if (c is '^' or '*' or '/' or '+' or '-')
            {
                while (stack.Count > 0 && Precedence(stack[^1]) >= Precedence(c))
                {
                    output.Add(stack[^1].ToString());
                    stack.RemoveAt(stack.Count - 1);
                }

                stack.Add(c);
                continue;
            }

            if (c == '(')
            {
                stack.Add(c);
                continue;
            }

            if (c == ')')
            {
                while (stack.Count > 0 && stack[^1] != '(')
                {
                    output.Add(stack[^1].ToString());
                    stack.RemoveAt(stack.Count - 1);
                }

                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
            }

            // 其它字符（空格等）原版也是跳过
        }

        while (stack.Count > 0)
        {
            output.Add(stack[^1].ToString());
            stack.RemoveAt(stack.Count - 1);
        }

        return output;
    }

    /// <summary>原版优先级表（<c>sub_140309180</c>）。</summary>
    internal static int Precedence(char op) => op switch
    {
        '(' => 0,
        '+' or '-' => 1,
        '*' or '/' => 2,
        '^' => 3,
        _ => 100,
    };

    /// <summary>复刻 <c>sub_140308F70</c>：Y 取栈顶、X 取次顶（缺 ⇒ 0），算式一律 <c>X op Y</c>。</summary>
    internal static double EvaluatePostfix(IReadOnlyList<string> rpn)
    {
        var stack = new List<double>();
        foreach (string token in rpn)
        {
            if (token.Length == 0)
            {
                continue;
            }

            if (char.IsAsciiDigit(token[0]))
            {
                stack.Add(double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    ? number
                    : EmptyOperand);
                continue;
            }

            char op = token[0];
            double y = stack.Count > 0 ? stack[^1] : EmptyOperand;
            if (stack.Count > 0)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            double x = stack.Count > 0 ? stack[^1] : EmptyOperand;
            if (stack.Count > 0)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            double result = op switch
            {
                '*' => x * y,
                '+' => x + y,
                '-' => x - y,
                '/' => y == 0.0 ? DivByZero : x / y,
                '^' => Math.Pow(x, y),
                _ => EmptyOperand,
            };
            stack.Add(result);
        }

        return stack.Count > 0 ? stack[^1] : EmptyOperand;
    }
}
