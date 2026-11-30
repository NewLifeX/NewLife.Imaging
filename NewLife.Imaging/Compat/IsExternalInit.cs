#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>让 record 与 init 访问器在旧目标框架上通过编译。</summary>
internal static class IsExternalInit { }
#endif
