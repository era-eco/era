using System.IO;
using Era.M1.Bytecode;
using Era.M1.Compiler.Codegen;
using Era.M1.Compiler.Parser;
using Era.M1.Compiler.Sema;
using Era.M1.Loader;
using Era.M1.Vm;

namespace Era.M1.Tests
{
    public sealed class Wave4FoundationsTests
    {
        private static string CompileRoundTripAndRun(string source, string virtualPath)
        {
            ProgramNode ast = ModuleLoader.LoadSource(source, virtualPath);
            ResolvedProgram resolved = SemanticAnalyzer.Analyze(ast);
            ErabModule compiled = BytecodeEmitter.Emit(resolved);
            byte[] bytes = ErabWriter.Serialize(compiled);
            ErabModule loaded = ErabReader.Deserialize(bytes);
            ErabValidator.Validate(loaded);

            StringWriter sw = new StringWriter();
            VirtualMachine vm = new VirtualMachine(loaded, sw, new DefaultVmHost());
            vm.Execute();
            return sw.ToString().Replace("\r\n", "\n");
        }

        [Test]
        public void Matrix_Vector_Operations_And_Errors()
        {
            string src =
                "use Matrix\n" +
                "List of double aList = new List of double();\n" +
                "aList.add(3.0); aList.add(4.0);\n" +
                "Vector a = Vector.fromList(aList);\n" +
                "aList.set(0, 99.0);\n" +
                "print a.size(), a.get(0), a.get(1);\n" +
                "print a.toString();\n" +
                "\n" +
                "Vector z = Vector.zeros(2);\n" +
                "z.set(0, 1.0).set(1, 2.0);\n" +
                "Vector sum = a.add(z);\n" +
                "Vector diff = a.subtract(z);\n" +
                "Vector scaled = z.scale(3.0);\n" +
                "print sum.toString();\n" +
                "print diff.toString();\n" +
                "print scaled.toString();\n" +
                "print a.dot(z);\n" +
                "print a.norm();\n" +
                "Vector u = a.normalize();\n" +
                "print u.get(0), u.get(1), u.norm() > 0.9999 && u.norm() < 1.0001;\n" +
                "\n" +
                "List of double copy = a.toList();\n" +
                "copy.set(0, -1.0);\n" +
                "print a.get(0);\n" +
                "\n" +
                "bool caughtZeroNorm = false;\n" +
                "try {\n" +
                "    Vector.zeros(3).normalize();\n" +
                "} catch ArithmeticError as err {\n" +
                "    caughtZeroNorm = true;\n" +
                "}\n" +
                "bool caughtDimMismatch = false;\n" +
                "try {\n" +
                "    a.add(Vector.zeros(3));\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtDimMismatch = true;\n" +
                "}\n" +
                "bool caughtBadIdx = false;\n" +
                "try {\n" +
                "    a.get(2);\n" +
                "} catch IndexOutOfBoundsError as err {\n" +
                "    caughtBadIdx = true;\n" +
                "}\n" +
                "bool caughtNegSize = false;\n" +
                "try {\n" +
                "    Vector.zeros(0);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNegSize = true;\n" +
                "}\n" +
                "print caughtZeroNorm, caughtDimMismatch, caughtBadIdx, caughtNegSize;\n";

            string expected =
                "2 3 4\n" +
                "[3, 4]\n" +
                "[4, 6]\n" +
                "[2, 2]\n" +
                "[3, 6]\n" +
                "11\n" +
                "5\n" +
                "0.6 0.8 true\n" +
                "3\n" +
                "true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave4_vector.era"), "Matrix Vector operations");
        }

        [Test]
        public void Matrix_Operations_And_Errors()
        {
            string src =
                "use Matrix\n" +
                "Matrix eye = Matrix.identity(3);\n" +
                "print eye.getRows(), eye.getCols(), eye.trace(), eye.determinant3x3();\n" +
                "\n" +
                "List of List of double rowsA = new List of List of double();\n" +
                "List of double r0 = new List of double(); r0.add(1.0); r0.add(2.0); r0.add(3.0);\n" +
                "List of double r1 = new List of double(); r1.add(4.0); r1.add(5.0); r1.add(6.0);\n" +
                "rowsA.add(r0); rowsA.add(r1);\n" +
                "Matrix A = Matrix.fromRows(rowsA);\n" +
                "print A.toString();\n" +
                "\n" +
                "Matrix At = A.transpose();\n" +
                "print At.getRows(), At.getCols(), At.get(2, 1);\n" +
                "\n" +
                "Matrix prod = A.multiply(At);\n" +
                "print prod.getRows(), prod.getCols(), prod.get(0, 0), prod.get(0, 1), prod.get(1, 1);\n" +
                "\n" +
                "List of double vList = new List of double();\n" +
                "vList.add(1.0); vList.add(2.0); vList.add(3.0);\n" +
                "Vector v = Vector.fromList(vList);\n" +
                "print A.matVec(v).toString();\n" +
                "\n" +
                "Matrix m2 = Matrix.zeros(2, 2);\n" +
                "m2.set(0, 0, 3.0).set(0, 1, 8.0).set(1, 0, 4.0).set(1, 1, 6.0);\n" +
                "print m2.determinant2x2();\n" +
                "Matrix m2Add = m2.add(Matrix.identity(2));\n" +
                "Matrix m2Sub = m2Add.subtract(Matrix.identity(2));\n" +
                "Matrix m2Scaled = m2.scale(0.5);\n" +
                "print m2Add.trace(), m2Sub.get(0, 0), m2Scaled.get(0, 1);\n" +
                "\n" +
                "List of List of double rows3 = new List of List of double();\n" +
                "List of double s0 = new List of double(); s0.add(6.0); s0.add(1.0); s0.add(1.0);\n" +
                "List of double s1 = new List of double(); s1.add(4.0); s1.add(-2.0); s1.add(5.0);\n" +
                "List of double s2 = new List of double(); s2.add(2.0); s2.add(8.0); s2.add(7.0);\n" +
                "rows3.add(s0); rows3.add(s1); rows3.add(s2);\n" +
                "print Matrix.fromRows(rows3).determinant3x3();\n" +
                "\n" +
                "bool caughtRagged = false;\n" +
                "try {\n" +
                "    List of List of double bad = new List of List of double();\n" +
                "    List of double b0 = new List of double(); b0.add(1.0); b0.add(2.0);\n" +
                "    List of double b1 = new List of double(); b1.add(3.0);\n" +
                "    bad.add(b0); bad.add(b1);\n" +
                "    Matrix.fromRows(bad);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtRagged = true;\n" +
                "}\n" +
                "bool caughtNonSquareTrace = false;\n" +
                "try {\n" +
                "    A.trace();\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtNonSquareTrace = true;\n" +
                "}\n" +
                "bool caughtBadDet2 = false;\n" +
                "try {\n" +
                "    eye.determinant2x2();\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtBadDet2 = true;\n" +
                "}\n" +
                "bool caughtBadDet3 = false;\n" +
                "try {\n" +
                "    m2.determinant3x3();\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtBadDet3 = true;\n" +
                "}\n" +
                "bool caughtMulMismatch = false;\n" +
                "try {\n" +
                "    A.multiply(m2);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtMulMismatch = true;\n" +
                "}\n" +
                "bool caughtMatVecMismatch = false;\n" +
                "try {\n" +
                "    A.matVec(Vector.zeros(2));\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtMatVecMismatch = true;\n" +
                "}\n" +
                "bool caughtBadIdx = false;\n" +
                "try {\n" +
                "    A.get(0, 3);\n" +
                "} catch IndexOutOfBoundsError as err {\n" +
                "    caughtBadIdx = true;\n" +
                "}\n" +
                "bool caughtZeroShape = false;\n" +
                "try {\n" +
                "    Matrix.zeros(0, 2);\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtZeroShape = true;\n" +
                "}\n" +
                "print caughtRagged, caughtNonSquareTrace, caughtBadDet2, caughtBadDet3;\n" +
                "print caughtMulMismatch, caughtMatVecMismatch, caughtBadIdx, caughtZeroShape;\n";

            string expected =
                "3 3 3 1\n" +
                "[[1, 2, 3], [4, 5, 6]]\n" +
                "3 2 6\n" +
                "2 2 14 32 77\n" +
                "[14, 32]\n" +
                "-14\n" +
                "11 3 4\n" +
                "-306\n" +
                "true true true true\n" +
                "true true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave4_matrix.era"), "Matrix operations");
        }

        [Test]
        public void HttpCodec_Request_Parse_Headers_And_Query()
        {
            string src =
                "use era.data.http_codec\n" +
                "String raw = \"POST /api/search?q=hello+world&tag=a%26b&flag HTTP/1.1\\r\\n\" +\n" +
                "    \"Host: era.aisdop.tech\\r\\n\" +\n" +
                "    \"Content-Type: application/json\\r\\n\" +\n" +
                "    \"X-Multi: one\\r\\n\" +\n" +
                "    \"x-multi: two\\r\\n\" +\n" +
                "    \"\\r\\n\" +\n" +
                "    \"{\\\"ok\\\":true}\";\n" +
                "HttpRequest req = HttpCodec.parseRequest(raw);\n" +
                "print req.getMethod(), req.getPath(), req.getVersion();\n" +
                "print req.getRawQuery();\n" +
                "print req.hasHeader(\"HOST\"), req.hasHeader(\"Missing\");\n" +
                "print req.getHeader(\"host\");\n" +
                "print req.getHeader(\"CONTENT-TYPE\");\n" +
                "print req.getHeader(\"X-MULTI\");\n" +
                "print req.getHeader(\"missing\").length;\n" +
                "print req.getQueryParam(\"q\");\n" +
                "print req.getQueryParam(\"tag\");\n" +
                "print req.getQueryParam(\"flag\").length;\n" +
                "print req.getBody();\n" +
                "\n" +
                "String enc = HttpCodec.urlEncode(\"a b&c=1~test-2_3.4\");\n" +
                "print enc;\n" +
                "print HttpCodec.urlDecode(enc);\n" +
                "print HttpCodec.urlDecode(\"hello+era%21\");\n" +
                "\n" +
                "String lfRaw = \"GET /health HTTP/1.0\\nHost: localhost\\n\\n\";\n" +
                "HttpRequest lfReq = HttpCodec.parseRequest(lfRaw);\n" +
                "print lfReq.getMethod(), lfReq.getPath(), lfReq.getVersion(), lfReq.getHeader(\"Host\");\n";

            string expected =
                "POST /api/search HTTP/1.1\n" +
                "q=hello+world&tag=a%26b&flag\n" +
                "true false\n" +
                "era.aisdop.tech\n" +
                "application/json\n" +
                "one, two\n" +
                "0\n" +
                "hello world\n" +
                "a&b\n" +
                "0\n" +
                "{\"ok\":true}\n" +
                "a%20b%26c%3D1~test-2_3.4\n" +
                "a b&c=1~test-2_3.4\n" +
                "hello era!\n" +
                "GET /health HTTP/1.0 localhost\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave4_http_req.era"), "HttpCodec request parsing");
        }

        [Test]
        public void HttpCodec_Response_Serialize_And_Errors()
        {
            string src =
                "use era.data.http_codec\n" +
                "HttpResponse r1 = HttpResponse.ok(\"hi\");\n" +
                "r1.setHeader(\"X-Mode\", \"dev\").setHeader(\"x-mode\", \"prod\");\n" +
                "print r1.getStatusCode(), r1.getReason(), r1.getHeader(\"X-MODE\"), r1.getBody();\n" +
                "String wire1 = r1.serialize();\n" +
                "print wire1 == \"HTTP/1.1 200 OK\\r\\nContent-Type: text/plain; charset=utf-8\\r\\nX-Mode: prod\\r\\nContent-Length: 2\\r\\n\\r\\nhi\";\n" +
                "\n" +
                "HttpResponse r2 = HttpResponse.json(\"{\\\"n\\\":1}\");\n" +
                "print r2.getHeader(\"content-type\");\n" +
                "print r2.serialize() == \"HTTP/1.1 200 OK\\r\\nContent-Type: application/json; charset=utf-8\\r\\nContent-Length: 7\\r\\n\\r\\n{\\\"n\\\":1}\";\n" +
                "\n" +
                "HttpResponse r3 = HttpResponse.status(404, \"Not Found\", \"nope\");\n" +
                "print r3.serialize() == \"HTTP/1.1 404 Not Found\\r\\nContent-Length: 4\\r\\n\\r\\nnope\";\n" +
                "\n" +
                "bool caughtBadReqLine = false;\n" +
                "try {\n" +
                "    HttpCodec.parseRequest(\"BADLINE\\r\\n\\r\\n\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtBadReqLine = true;\n" +
                "}\n" +
                "bool caughtBadHeader = false;\n" +
                "try {\n" +
                "    HttpCodec.parseRequest(\"GET / HTTP/1.1\\r\\nNoColon\\r\\n\\r\\n\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtBadHeader = true;\n" +
                "}\n" +
                "bool caughtSpaceHeader = false;\n" +
                "try {\n" +
                "    HttpCodec.parseRequest(\"GET / HTTP/1.1\\r\\nBad Name: v\\r\\n\\r\\n\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtSpaceHeader = true;\n" +
                "}\n" +
                "bool caughtUnterminated = false;\n" +
                "try {\n" +
                "    HttpCodec.parseRequest(\"GET / HTTP/1.1\\r\\nHost: a\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtUnterminated = true;\n" +
                "}\n" +
                "bool caughtBadPct = false;\n" +
                "try {\n" +
                "    HttpCodec.urlDecode(\"%ZZ\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtBadPct = true;\n" +
                "}\n" +
                "bool caughtShortPct = false;\n" +
                "try {\n" +
                "    HttpCodec.urlDecode(\"%2\");\n" +
                "} catch ParseError as err {\n" +
                "    caughtShortPct = true;\n" +
                "}\n" +
                "bool caughtCrlfHeader = false;\n" +
                "try {\n" +
                "    r1.setHeader(\"X-Bad\", \"a\\r\\nb\");\n" +
                "} catch InvalidArgumentError as err {\n" +
                "    caughtCrlfHeader = true;\n" +
                "}\n" +
                "print caughtBadReqLine, caughtBadHeader, caughtSpaceHeader, caughtUnterminated;\n" +
                "print caughtBadPct, caughtShortPct, caughtCrlfHeader;\n";

            string expected =
                "200 OK prod hi\n" +
                "true\n" +
                "application/json; charset=utf-8\n" +
                "true\n" +
                "true\n" +
                "true true true true\n" +
                "true true true\n";

            Assert.Equal(expected, CompileRoundTripAndRun(src, "wave4_http_res.era"), "HttpCodec response serialization and errors");
        }
    }
}
