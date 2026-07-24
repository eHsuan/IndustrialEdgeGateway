using System.Collections.Generic;
using IndustrialEdgeGateway.Application.Expressions;
using Xunit;

namespace IndustrialEdgeGateway.Tests;

public class ExpressionTests
{
    [Fact]
    public void ComparisonNode_ShouldEvaluateCorrectly()
    {
        var node = new ComparisonNode
        {
            Address = "D100",
            Operator = ">",
            Value = 50
        };

        var current = new Dictionary<string, object> { { "D100", 60 } };
        var previous = new Dictionary<string, object>();

        Assert.True(node.Evaluate(current, previous));

        current["D100"] = 40;
        Assert.False(node.Evaluate(current, previous));
    }

    [Fact]
    public void FunctionNode_RisingEdge_ShouldEvaluateCorrectly()
    {
        var node = new FunctionNode
        {
            FunctionName = "RISING",
            Address = "M0"
        };

        var previous = new Dictionary<string, object> { { "M0", 0 } };
        var current = new Dictionary<string, object> { { "M0", 1 } };

        Assert.True(node.Evaluate(current, previous));

        // Stayed at 1
        previous["M0"] = 1;
        Assert.False(node.Evaluate(current, previous));
        
        // Fell to 0
        current["M0"] = 0;
        Assert.False(node.Evaluate(current, previous));
    }

    [Fact]
    public void ExpressionParser_ShouldParseSimpleRising()
    {
        var parser = new ExpressionParser();
        var node = parser.Parse("RISING(M0)");

        Assert.IsType<FunctionNode>(node);
        var fNode = (FunctionNode)node;
        Assert.Equal("RISING", fNode.FunctionName);
        Assert.Equal("M0", fNode.Address);
    }

    [Fact]
    public void ExpressionParser_ShouldParseComplexLogic()
    {
        var parser = new ExpressionParser();
        var node = parser.Parse("RISING(M0) AND (D100 > 80 OR D200 < 50)");

        Assert.IsType<BinaryNode>(node);
        var bNode = (BinaryNode)node;
        Assert.Equal("AND", bNode.Operator);
        
        Assert.IsType<FunctionNode>(bNode.Left);
        Assert.IsType<BinaryNode>(bNode.Right);
        
        var rightNode = (BinaryNode)bNode.Right;
        Assert.Equal("OR", rightNode.Operator);
    }

    [Fact]
    public void ComplexLogic_ShouldEvaluateCorrectly()
    {
        var parser = new ExpressionParser();
        var node = parser.Parse("RISING(M0) AND D100 > 80");

        var previous = new Dictionary<string, object> { { "M0", 0 }, { "D100", 90 } };
        var current = new Dictionary<string, object> { { "M0", 1 }, { "D100", 90 } };

        Assert.True(node.Evaluate(current, previous));

        current["D100"] = 70;
        Assert.False(node.Evaluate(current, previous));
    }
}
