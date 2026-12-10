using System.Text;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Sidequest;
using Aikido.Zen.DotNetCore.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Moq;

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
        public async Task UrlEncodedUsesCaseInsensitiveLookupsAndKeepsStrings()
        {
            var selected = await ReadForm("application/x-www-form-urlencoded; charset=UTF-8",
                "A=true&na%5Bme%5D=Caf%C3%A9+au+lait&x.y=42&private=skip", ["a", "A", "na[me]", "x.y"]);
            Assert.That(selected, Is.EqualTo(new Dictionary<string, object>
            {
                ["a"] = "true", ["na[me]"] = "Café au lait", ["x.y"] = "42"
            }));
        }

        [TestCase("application/json", "[]", 10)]
        [TestCase("application/json", "{\"a\":2}", 6)]
        [TestCase("text/plain", "a=1", 10)]
        [TestCase("application/json", "{", 16)]
        public async Task InvalidFormLeavesBodyForTheApp(string contentType, string body, int limit)
        {
            Assert.That(await ReadForm(contentType, body, ["a"], limit), Is.Null);
        }

        [TestCase("answer=one&answer=two", "one,two")]
        [TestCase("answer=one&%41nswer=two", "one,two")]
        [TestCase("other=one&other=two&answer=ok", "ok")]
        [TestCase("answer&answer=two", null)]
        [TestCase("ignored&answer=two", null)]
        [TestCase("answer=one%2Ctwo", "one,two")]
        [TestCase("answer=%ZZ", "%ZZ")]
        [TestCase("answer=", "")]
        public async Task UrlEncodedUsesCapturedFieldValues(string body, string? expected)
        {
            var selected = await ReadForm("application/x-www-form-urlencoded", body, ["answer"]);
            Assert.That(selected?["answer"], Is.EqualTo(expected));
        }

        [TestCase("application/json", "{\"answer\":\"café\"}")]
        [TestCase("application/x-www-form-urlencoded", "answer=café")]
        public async Task UsesFieldsDecodedWithTheRequestCharset(string contentType, string body)
        {
            var selected = await ReadForm(contentType + "; charset=utf-16", body, ["answer"], bodyEncoding: Encoding.Unicode);
            Assert.That(selected?["answer"], Is.EqualTo("café"));
        }

        [TestCase(32769, false)]
        [TestCase(32770, true)]
        [TestCase(int.MaxValue, true)]
        public async Task FormHonorsConfiguredByteLimit(int limit, bool accepted)
        {
            var value = new string('x', 32 * 1024);
            var fields = await ReadForm("application/x-www-form-urlencoded", "a=" + value, ["a"], limit);
            Assert.That(fields?["a"], Is.EqualTo(accepted ? value : null));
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
            int limit = 512, StringValues encoding = default, Encoding? bodyEncoding = null)
        {
            var bytes = (bodyEncoding ?? Encoding.UTF8).GetBytes(body);
            var mock = new Mock<MemoryStream>(bytes) { CallBase = true };
            using var stream = mock.Object;
            var request = new DefaultHttpContext().Request;
            request.Body = stream;
            request.Method = "POST";
            request.Host = new HostString("localhost");
            request.Scheme = "http";
            request.Path = "/form";
            request.Headers.ContentType = type;
            if (encoding.Count > 0)
            {
                request.Headers.ContentEncoding = encoding;
            }
            await new ContextMiddleware([]).InvokeAsync(request.HttpContext, _ => Task.CompletedTask);
            var context = (Context)request.HttpContext.Items["Aikido.Zen.Context"]!;
            stream.Position = 2;
            mock.Invocations.Clear();
            var fieldsRead = SidequestFormFields.Select(context, request.ContentType, fields, limit);
            Assert.That(mock.Invocations.Any(call => call.Method.Name.StartsWith("Read")), Is.False);
            Assert.That(stream.Position, Is.EqualTo(2));
            Assert.That(stream.ToArray(), Is.EqualTo(bytes));
            return fieldsRead;
        }
    }
}
