using System;
using System.Collections.Generic;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Tests
{
    public sealed class LexerTests
    {
        [Test]
        public void Keywords_AreCaseSensitive_And_IdentifiersMatchSpec()
        {
            string src = "function using and returns return print number void end Function NUMBER _x1 a_2b";
            Lexer lexer = new Lexer("kw.era", src);
            List<Token> tokens = lexer.Tokenize();

            TokenKind[] expectedKinds = new TokenKind[]
            {
                TokenKind.KwFunction,
                TokenKind.KwUsing,
                TokenKind.KwAnd,
                TokenKind.KwReturns,
                TokenKind.KwReturn,
                TokenKind.KwPrint,
                TokenKind.KwNumber,
                TokenKind.KwVoid,
                TokenKind.KwEnd,
                TokenKind.Ident,
                TokenKind.Ident,
                TokenKind.Ident,
                TokenKind.Ident,
                TokenKind.Eof
            };

            Assert.Equal(expectedKinds.Length, tokens.Count, "Token count mismatch");
            for (int i = 0; i < expectedKinds.Length; i++)
            {
                Assert.Equal(expectedKinds[i], tokens[i].Kind, "Token kind at index " + i);
            }

            Assert.Equal("Function", tokens[9].Lexeme, "Case-sensitive Function");
            Assert.Equal("NUMBER", tokens[10].Lexeme, "Case-sensitive NUMBER");
            Assert.Equal("_x1", tokens[11].Lexeme, "Underscore ident");
            Assert.Equal("a_2b", tokens[12].Lexeme, "Alphanumeric ident");
        }

        [Test]
        public void Numbers_DotDisambiguation_And_Decimals()
        {
            string src = "42. 3.14. 0.5 1.2.3";
            Lexer lexer = new Lexer("nums.era", src);
            List<Token> tokens = lexer.Tokenize();

            Assert.Equal(9, tokens.Count, "Expected 8 tokens + Eof");

            Assert.Equal(TokenKind.Number, tokens[0].Kind, "42 token");
            Assert.Equal("42", tokens[0].Lexeme, "42 lexeme");
            Assert.Near(42.0, tokens[0].NumberValue, 1e-12, "42 value");
            Assert.Equal(TokenKind.Dot, tokens[1].Kind, "Dot after 42");

            Assert.Equal(TokenKind.Number, tokens[2].Kind, "3.14 token");
            Assert.Equal("3.14", tokens[2].Lexeme, "3.14 lexeme");
            Assert.Near(3.14, tokens[2].NumberValue, 1e-12, "3.14 value");
            Assert.Equal(TokenKind.Dot, tokens[3].Kind, "Dot after 3.14");

            Assert.Equal(TokenKind.Number, tokens[4].Kind, "0.5 token");
            Assert.Near(0.5, tokens[4].NumberValue, 1e-12, "0.5 value");

            Assert.Equal(TokenKind.Number, tokens[5].Kind, "1.2 token");
            Assert.Near(1.2, tokens[5].NumberValue, 1e-12, "1.2 value");
            Assert.Equal(TokenKind.Dot, tokens[6].Kind, "Dot before 3");
            Assert.Equal(TokenKind.Number, tokens[7].Kind, "3 token");
            Assert.Near(3.0, tokens[7].NumberValue, 1e-12, "3 value");

            Assert.Equal(TokenKind.Eof, tokens[8].Kind, "Eof");
        }

        [Test]
        public void NumberOverflow_ThrowsLexerExceptionAtStartSpan()
        {
            string huge = "  " + new string('9', 400);
            Lexer lexer = new Lexer("overflow.era", huge);
            LexerException ex = Assert.Throws<LexerException>(
                delegate() { lexer.Tokenize(); },
                "Overflow literal should throw LexerException");

            Assert.Equal(new SourceSpan("overflow.era", 1, 3), ex.Span, "Overflow span");
        }

        [Test]
        public void Operators_And_Punctuation_AllLexed()
        {
            string src = "+ - * / = ( ) { } , . ;";
            Lexer lexer = new Lexer("ops.era", src);
            List<Token> tokens = lexer.Tokenize();

            TokenKind[] expected = new TokenKind[]
            {
                TokenKind.Plus, TokenKind.Minus, TokenKind.Star, TokenKind.Slash,
                TokenKind.Equals, TokenKind.LParen, TokenKind.RParen,
                TokenKind.LBrace, TokenKind.RBrace, TokenKind.Comma,
                TokenKind.Dot, TokenKind.Semicolon, TokenKind.Eof
            };

            Assert.Equal(expected.Length, tokens.Count, "Operators token count");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], tokens[i].Kind, "Operator kind at " + i);
            }
        }

        [Test]
        public void Comments_LineAndBlock_And_NewlineColumnTracking()
        {
            string src =
                "a // line comment\r\n" +
                "  /* block\n" +
                "     comment */ b\r" +
                "c";

            Lexer lexer = new Lexer("comments.era", src);
            List<Token> tokens = lexer.Tokenize();

            Assert.Equal(5, tokens.Count, "a, Newline, b, c, Eof (lone CR ignored)");
            Assert.Equal("a", tokens[0].Lexeme, "a token");
            Assert.Equal(TokenKind.Newline, tokens[1].Kind, "CRLF token");
            Assert.Equal("b", tokens[2].Lexeme, "b token");
            Assert.Equal("c", tokens[3].Lexeme, "c token");
            Assert.Equal(TokenKind.Eof, tokens[4].Kind, "Eof token");
        }

        [Test]
        public void Newlines_And_Columns_TrackedAccurately()
        {
            string src =
                "a // skip\r\n" +
                "  /* line2\n" +
                "line3 */ b\n" +
                "  c";

            Lexer lexer = new Lexer("spans.era", src);
            List<Token> tokens = lexer.Tokenize();

            // Tokens: a(1,1), Newline(1,10), b(3,10), Newline(3,11), c(4,3), Eof(4,4)
            Assert.Equal(6, tokens.Count, "Expected 6 tokens");

            Assert.Equal("a", tokens[0].Lexeme, "token 0");
            Assert.Equal(new SourceSpan("spans.era", 1, 1), tokens[0].Span, "a span");

            Assert.Equal(TokenKind.Newline, tokens[1].Kind, "token 1 newline");
            Assert.Equal("\r\n", tokens[1].Lexeme, "CRLF lexeme");
            Assert.Equal(new SourceSpan("spans.era", 1, 10), tokens[1].Span, "newline 1 span");

            Assert.Equal("b", tokens[2].Lexeme, "token 2");
            Assert.Equal(new SourceSpan("spans.era", 3, 10), tokens[2].Span, "b span after block comment");

            Assert.Equal(TokenKind.Newline, tokens[3].Kind, "token 3 newline");
            Assert.Equal(new SourceSpan("spans.era", 3, 11), tokens[3].Span, "newline 2 span");

            Assert.Equal("c", tokens[4].Lexeme, "token 4");
            Assert.Equal(new SourceSpan("spans.era", 4, 3), tokens[4].Span, "c span");

            Assert.Equal(TokenKind.Eof, tokens[5].Kind, "Eof token");
            Assert.Equal(new SourceSpan("spans.era", 4, 4), tokens[5].Span, "Eof span");
        }

        [Test]
        public void UnterminatedBlockComment_ThrowsAtStartSpan()
        {
            string src = "x = 1\n  /* unclosed\n  more";
            Lexer lexer = new Lexer("bad_comment.era", src);
            LexerException ex = Assert.Throws<LexerException>(
                delegate() { lexer.Tokenize(); },
                "Unterminated block comment should throw");

            Assert.Equal(new SourceSpan("bad_comment.era", 2, 3), ex.Span, "Block comment start span");
        }

        [Test]
        public void UnknownCharacter_ThrowsAtExactSpan()
        {
            string src = "print 1\n  @";
            Lexer lexer = new Lexer("bad_char.era", src);
            LexerException ex = Assert.Throws<LexerException>(
                delegate() { lexer.Tokenize(); },
                "Unknown character should throw");

            Assert.Equal(new SourceSpan("bad_char.era", 2, 3), ex.Span, "Unknown character span");
        }
    }
}
