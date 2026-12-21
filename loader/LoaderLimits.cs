using System;
using Era.M1.Bytecode;

namespace Era.M1.Loader
{
    public sealed class LoaderLimits
    {
        public const int DefaultMaxFileBytes = 16 * 1024 * 1024;
        public const int DefaultMaxSymbols = 65536;
        public const int DefaultMaxSymbolBytes = 65536;
        public const int DefaultMaxConstants = 65536;
        public const int DefaultMaxFunctions = 65536;
        public const int DefaultMaxInstructions = 1048576;
        public const int DefaultMaxRegistersPerFunction = 1024;
        public const int DefaultMaxSourceFiles = 65536;
        public const int DefaultMaxLineEntries = 1048576;

        public static readonly LoaderLimits Default = new LoaderLimits();

        public readonly int MaxFileBytes;
        public readonly int MaxSymbols;
        public readonly int MaxSymbolBytes;
        public readonly int MaxConstants;
        public readonly int MaxFunctions;
        public readonly int MaxInstructions;
        public readonly int MaxRegistersPerFunction;
        public readonly int MaxSourceFiles;
        public readonly int MaxLineEntries;

        public LoaderLimits()
            : this(
                DefaultMaxFileBytes,
                DefaultMaxSymbols,
                DefaultMaxSymbolBytes,
                DefaultMaxConstants,
                DefaultMaxFunctions,
                DefaultMaxInstructions,
                DefaultMaxRegistersPerFunction,
                DefaultMaxSourceFiles,
                DefaultMaxLineEntries)
        {
        }

        public LoaderLimits(
            int maxFileBytes,
            int maxSymbols,
            int maxSymbolBytes,
            int maxConstants,
            int maxFunctions,
            int maxInstructions,
            int maxRegistersPerFunction)
            : this(
                maxFileBytes,
                maxSymbols,
                maxSymbolBytes,
                maxConstants,
                maxFunctions,
                maxInstructions,
                maxRegistersPerFunction,
                DefaultMaxSourceFiles,
                DefaultMaxLineEntries)
        {
        }

        public LoaderLimits(
            int maxFileBytes,
            int maxSymbols,
            int maxSymbolBytes,
            int maxConstants,
            int maxFunctions,
            int maxInstructions,
            int maxRegistersPerFunction,
            int maxSourceFiles,
            int maxLineEntries)
        {
            if (maxFileBytes <= 0 || maxFileBytes > ErabModule.MaxFileBytes)
            {
                throw new ArgumentOutOfRangeException(
                    "maxFileBytes",
                    "MaxFileBytes must be between 1 and ErabModule.MaxFileBytes.");
            }
            if (maxSymbols < 0)
            {
                throw new ArgumentOutOfRangeException(
                    "maxSymbols",
                    "MaxSymbols must be non-negative.");
            }
            if (maxSymbolBytes < 0 || maxSymbolBytes > ErabModule.MaxFileBytes)
            {
                throw new ArgumentOutOfRangeException(
                    "maxSymbolBytes",
                    "MaxSymbolBytes must be between 0 and ErabModule.MaxFileBytes.");
            }
            if (maxConstants < 0 || maxConstants > 65536)
            {
                throw new ArgumentOutOfRangeException(
                    "maxConstants",
                    "MaxConstants must be between 0 and 65536.");
            }
            if (maxFunctions < 0 || maxFunctions > 65536)
            {
                throw new ArgumentOutOfRangeException(
                    "maxFunctions",
                    "MaxFunctions must be between 0 and 65536.");
            }
            if (maxInstructions < 0)
            {
                throw new ArgumentOutOfRangeException(
                    "maxInstructions",
                    "MaxInstructions must be non-negative.");
            }
            if (maxRegistersPerFunction < 0 || maxRegistersPerFunction > 65535)
            {
                throw new ArgumentOutOfRangeException(
                    "maxRegistersPerFunction",
                    "MaxRegistersPerFunction must be between 0 and 65535.");
            }
            if (maxSourceFiles < 0 || maxSourceFiles > 65536)
            {
                throw new ArgumentOutOfRangeException(
                    "maxSourceFiles",
                    "MaxSourceFiles must be between 0 and 65536.");
            }
            if (maxLineEntries < 0)
            {
                throw new ArgumentOutOfRangeException(
                    "maxLineEntries",
                    "MaxLineEntries must be non-negative.");
            }

            MaxFileBytes = maxFileBytes;
            MaxSymbols = maxSymbols;
            MaxSymbolBytes = maxSymbolBytes;
            MaxConstants = maxConstants;
            MaxFunctions = maxFunctions;
            MaxInstructions = maxInstructions;
            MaxRegistersPerFunction = maxRegistersPerFunction;
            MaxSourceFiles = maxSourceFiles;
            MaxLineEntries = maxLineEntries;
        }
    }
}
