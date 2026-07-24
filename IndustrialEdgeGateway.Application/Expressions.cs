using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace IndustrialEdgeGateway.Application.Expressions;

public interface IExpressionNode
{
    bool Evaluate(Dictionary<string, object> current, Dictionary<string, object> previous);
}

public class BinaryNode : IExpressionNode
{
    public required IExpressionNode Left { get; set; }
    public required IExpressionNode Right { get; set; }
    public required string Operator { get; set; }

    public bool Evaluate(Dictionary<string, object> current, Dictionary<string, object> previous)
    {
        return Operator.ToUpper() switch
        {
            "AND" => Left.Evaluate(current, previous) && Right.Evaluate(current, previous),
            "OR" => Left.Evaluate(current, previous) || Right.Evaluate(current, previous),
            _ => throw new NotSupportedException($"Operator {Operator} not supported")
        };
    }
}

public class ComparisonNode : IExpressionNode
{
    public required string Address { get; set; }
    public required string Operator { get; set; }
    public required object Value { get; set; }

    public bool Evaluate(Dictionary<string, object> current, Dictionary<string, object> previous)
    {
        if (!current.TryGetValue(Address, out var rawValue)) return false;
        
        try 
        {
            var left = Convert.ToDouble(rawValue);
            var right = Convert.ToDouble(Value);

            return Operator switch
            {
                "==" => Math.Abs(left - right) < 0.0001,
                "!=" => Math.Abs(left - right) > 0.0001,
                ">" => left > right,
                "<" => left < right,
                ">=" => left >= right,
                "<=" => left <= right,
                _ => false
            };
        }
        catch { return false; }
    }
}

public class FunctionNode : IExpressionNode
{
    public required string FunctionName { get; set; }
    public required string Address { get; set; }

    public bool Evaluate(Dictionary<string, object> current, Dictionary<string, object> previous)
    {
        current.TryGetValue(Address, out var currVal);
        previous.TryGetValue(Address, out var prevVal);

        return FunctionName.ToUpper() switch
        {
            "RISING" => IsTrue(currVal) && !IsTrue(prevVal),
            "FALLING" => !IsTrue(currVal) && IsTrue(prevVal),
            "CHANGE" => !Equals(currVal, prevVal),
            _ => false
        };
    }

    private bool IsTrue(object? val)
    {
        if (val == null) return false;
        if (val is bool b) return b;
        if (val is int i) return i != 0;
        if (double.TryParse(val.ToString(), out var d)) return Math.Abs(d) > 0.0001;
        return false;
    }
}

public class ExpressionParser
{
    public IExpressionNode Parse(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) 
            return new ComparisonNode { Address = "UNKNOWN", Operator = "==", Value = 0 };

        // Handle logical composition (AND / OR) - Simplified Recursive Descent
        if (expression.Contains(" AND ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = SplitByTopLevelOperator(expression, "AND");
            if (parts.Length > 1)
            {
                return new BinaryNode
                {
                    Operator = "AND",
                    Left = Parse(parts[0]),
                    Right = Parse(string.Join(" AND ", parts.Skip(1)))
                };
            }
        }

        if (expression.Contains(" OR ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = SplitByTopLevelOperator(expression, "OR");
            if (parts.Length > 1)
            {
                return new BinaryNode
                {
                    Operator = "OR",
                    Left = Parse(parts[0]),
                    Right = Parse(string.Join(" OR ", parts.Skip(1)))
                };
            }
        }

        // Strip parentheses
        var trimmed = expression.Trim();
        if (trimmed.StartsWith("(") && trimmed.EndsWith(")"))
        {
            return Parse(trimmed.Substring(1, trimmed.Length - 2));
        }

        // Handle Functions: RISING(M0)
        var functionMatch = Regex.Match(trimmed, @"^(RISING|FALLING|CHANGE)\(([^)]+)\)$", RegexOptions.IgnoreCase);
        if (functionMatch.Success)
        {
            return new FunctionNode
            {
                FunctionName = functionMatch.Groups[1].Value.ToUpper(),
                Address = functionMatch.Groups[2].Value.Trim()
            };
        }

        // Handle Comparisons: D100 > 50
        var compMatch = Regex.Match(trimmed, @"^(\w+)\s*(==|!=|>|<|>=|<=)\s*(\d+)$", RegexOptions.IgnoreCase);
        if (compMatch.Success)
        {
            return new ComparisonNode
            {
                Address = compMatch.Groups[1].Value,
                Operator = compMatch.Groups[2].Value,
                Value = compMatch.Groups[3].Value
            };
        }

        // Default to simple Rising edge if it's just an address
        return new FunctionNode { FunctionName = "RISING", Address = trimmed };
    }

    private string[] SplitByTopLevelOperator(string expression, string op)
    {
        // Simple logic to split by operator only if not inside parentheses
        var parts = new List<string>();
        int depth = 0;
        int lastPos = 0;
        var opWithSpaces = $" {op} ";

        for (int i = 0; i <= expression.Length - opWithSpaces.Length; i++)
        {
            if (expression[i] == '(') depth++;
            else if (expression[i] == ')') depth--;
            
            if (depth == 0 && string.Equals(expression.Substring(i, opWithSpaces.Length), opWithSpaces, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(expression.Substring(lastPos, i - lastPos).Trim());
                lastPos = i + opWithSpaces.Length;
                i = lastPos - 1;
            }
        }
        parts.Add(expression.Substring(lastPos).Trim());
        return parts.ToArray();
    }
}
