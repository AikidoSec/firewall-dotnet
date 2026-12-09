using System.Text;
using Aikido.Zen.Core.Sidequest;
using Aikido.Zen.DotNetCore.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Aikido.Zen.Tests.DotNetCore
{
    public class SidequestFormTests
    {
        [Test]
        public async Task JsonSelectsLiteralKeysAndPreservesScalarTypes()
        {
            const string body = """
                {"a.b":"literal","a":{"b":"nested"},"a[b]":false,"small":-2.5,"limit":9007199254740991,
                 "unsafe":9007199254740992,"overflow":1e999,"null":null,"list":[],"private":"omitted"}
                """;
            var selected = await ReadForm("application/json; charset=\"UTF-8\"", body,
                ["a.b", "a", "a[b]", "small", "limit", "unsafe", "overflow", "null", "list", "missing"]);
            Assert.That(selected, Is.EqualTo(new Dictionary<string, object>
            {
                ["a.b"] = "literal", ["a[b]"] = false, ["small"] = -2.5, ["limit"] = 9007199254740991d
            }));
        }

        [Test]
        public async Task UrlEncodedSelectsLiteralCaseSensitiveKeysAndKeepsStrings()
        {
            var selected = await ReadForm("application/x-www-form-urlencoded; charset=UTF-8",
                "A=true&a=false&na%5Bme%5D=Caf%C3%A9+au+lait&x.y=42&private=skip", ["A", "na[me]", "x.y"]);
            Assert.That(selected, Is.EqualTo(new Dictionary<string, object>
            {
                ["A"] = "true", ["na[me]"] = "Café au lait", ["x.y"] = "42"
            }));
        }

        [TestCase("application/json", "[]", 10)]
        [TestCase("application/json", "{\"a\":2}", 6)]
        [TestCase("application/json; charset=utf-16", "{}", 10)]
        [TestCase("text/plain", "a=1", 10)]
        [TestCase("application/x-www-form-urlencoded", "a=1&%61=2", 16)]
        public async Task InvalidFormLeavesBodyForTheApp(string contentType, string body, int limit)
        {
            Assert.That(await ReadForm(contentType, body, ["a"], limit), Is.Null);
        }

        [TestCase("answer=one&answer=two", null)]
        [TestCase("answer=one%2Ctwo", "one,two")]
        [TestCase("answer=", "")]
        public async Task RepeatedFieldsAndLiteralCommas(string body, string? expected)
        {
            var selected = await ReadForm("application/x-www-form-urlencoded", body, ["answer"]);
            Assert.That(selected?["answer"], Is.EqualTo(expected));
        }

        [Test]
        public async Task RepeatedContentTypeSkipsSubmission()
        {
            var selected = await ReadForm(new[] { "application/json", "text/plain" }, "{}", []);
            Assert.That(selected, Is.Null);
        }

        [Test]
        public async Task RepeatedContentEncodingSkipsSubmission()
        {
            var selected = await ReadForm("application/json", "{}", [], encoding: new[] { "identity", "gzip" });
            Assert.That(selected, Is.Null);
        }

        [TestCase("identity")]
        [TestCase("gzip")]
        [TestCase("identity, gzip")]
        public async Task ExplicitContentEncodingSkipsSubmission(string encoding)
        {
            Assert.That(await ReadForm("application/json", "{}", [], encoding: encoding), Is.Null);
        }

        private static async Task<Dictionary<string, object>?> ReadForm(StringValues type, string body, string[] fields,
            int limit = 512, StringValues encoding = default)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            using var stream = new MemoryStream(bytes) { Position = 2 };
            var request = new DefaultHttpContext().Request;
            request.Headers.ContentType = type;
            if (encoding.Count > 0)
            {
                request.Headers.ContentEncoding = encoding;
            }
            var formType = ContextMiddleware.GetBodyFormat(request).FormType;
            var fieldsRead = await SidequestForm.ReadAsync(stream, formType, fields, limit, CancellationToken.None);
            Assert.That(stream.Position, Is.EqualTo(2));
            Assert.That(stream.ToArray(), Is.EqualTo(bytes));
            return fieldsRead;
        }
    }
}
