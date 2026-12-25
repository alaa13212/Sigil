using System.Text.Json.Nodes;
using Sigil.Application.Services;

namespace Sigil.Application.Tests.Services;

public class MessagePackReaderTests
{
    private static string? Json(string hex) => MessagePackReader.ReadAll(Convert.FromHexString(hex)) is [var value] ? value?.ToJsonString() ?? "null" : null;

    [Theory]
    [InlineData("C0", "null")]
    [InlineData("C3", "true")]
    [InlineData("07", "7")]
    [InlineData("FF", "-1")]
    [InlineData("CCFF", "255")]
    [InlineData("CD0100", "256")]
    [InlineData("CE00010000", "65536")]
    [InlineData("CFFFFFFFFFFFFFFFFF", "18446744073709551615")]
    [InlineData("D080", "-128")]
    [InlineData("D1FF00", "-256")]
    [InlineData("D2FFFFFFFF", "-1")]
    [InlineData("D3FFFFFFFFFFFFFFFE", "-2")]
    [InlineData("CA3FC00000", "1.5")]
    [InlineData("CB3FF8000000000000", "1.5")]
    [InlineData("CB7FF0000000000000", "null")]
    [InlineData("A568656C6C6F", "\"hello\"")]
    [InlineData("D9026F6B", "\"ok\"")]
    [InlineData("DA00026F6B", "\"ok\"")]
    [InlineData("920102", "[1,2]")]
    [InlineData("DC0002C2C3", "[false,true]")]
    [InlineData("82A16101A162A163", "{\"a\":1,\"b\":\"c\"}")]
    [InlineData("DE0001A16190", "{\"a\":[]}")]
    public void Values_AreReadAsJson(string hex, string expected) => Json(hex).Should().Be(expected);

    [Theory]
    [InlineData("81A16101" + "82A161")]
    [InlineData("81A16101" + "DBFFFFFFFF61")]
    [InlineData("81A16101" + "DB0000FFFF61")]
    [InlineData("81A16101" + "C1")]
    public void WhatFollowsADamagedValue_IsLeftOut(string hex) => Json(hex).Should().Be("{\"a\":1}");

    [Fact]
    public void DeepNesting_IsRefused() => MessagePackReader.ReadAll(Enumerable.Repeat((byte)0x91, 100_000).ToArray()).Should().BeEmpty();

    [Fact]
    public void ValuesInARow_AreAllRead() =>
        MessagePackReader.ReadAll(Convert.FromHexString("81A1610181A16102")).OfType<JsonObject>().Select(o => o["a"]!.ToJsonString()).Should().Equal("1", "2");
}
