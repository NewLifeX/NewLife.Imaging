namespace NewLife.Imaging.Codecs.Jxl;

/// <summary>JPEG XL 模块化 MA 树</summary>
/// <remarks>
/// 解码端按广度优先顺序还原节点：每个节点先读「属性 + 1」的 token（0 表示叶子），
/// 叶子再依次读预测器、偏移、乘数对数与乘数位；分裂节点再读一次分裂值。
/// 子节点位置由解码顺序隐式确定，因此这里同样以广度优先顺序保存节点，
/// 叶子编号即 token 上下文。
/// </remarks>
internal sealed class JxlModularTree
{
    /// <summary>树节点</summary>
    internal sealed class Node
    {
        /// <summary>属性编号，-1 表示叶子</summary>
        public Int32 Property;

        /// <summary>分裂阈值，属性值大于该值时走向左子节点</summary>
        public Int32 SplitValue;

        /// <summary>左子节点索引</summary>
        public Int32 Left;

        /// <summary>右子节点索引</summary>
        public Int32 Right;

        /// <summary>预测器编号，5 为梯度预测</summary>
        public Int32 Predictor;

        /// <summary>预测偏移</summary>
        public Int32 Offset;

        /// <summary>乘数对数</summary>
        public Int32 MultiplierLog;

        /// <summary>乘数位，实际乘数为 (位+1) &lt;&lt; 对数</summary>
        public Int32 MultiplierBits;

        /// <summary>是否为叶子节点</summary>
        public Boolean IsLeaf => Property < 0;

        /// <summary>创建叶子节点</summary>
        /// <param name="predictor">预测器编号</param>
        /// <returns>叶子节点</returns>
        public static Node Leaf(Int32 predictor) => new() { Property = -1, Predictor = predictor };
    }

    private Int32[] _leafIds;

    /// <summary>节点列表，按广度优先顺序排列</summary>
    public List<Node> Nodes { get; } = [];

    /// <summary>叶子数量，等于 token 上下文数量</summary>
    public Int32 LeafCount
    {
        get
        {
            var count = 0;
            foreach (var node in Nodes)
            {
                if (node.IsLeaf) count++;
            }

            return count;
        }
    }

    /// <summary>创建单叶子树（全部像素共用梯度预测与同一个上下文）</summary>
    /// <returns>MA 树</returns>
    public static JxlModularTree CreateSingleLeaf()
    {
        var tree = new JxlModularTree();
        tree.Nodes.Add(Node.Leaf(5));

        return tree;
    }

    /// <summary>树节点数上限</summary>
    /// <remarks>
    /// 损坏码流可能让熵解码器以 0 位代价反复返回「分裂」token，使节点列表无限增长；
    /// 实际码流的 MA 树远小于该上限，超过即视为数据损坏。
    /// </remarks>
    public const Int32 MaxNodes = 1 << 16;

    /// <summary>从 token 流还原 MA 树</summary>
    /// <param name="reader">树 token 读取器，6 个上下文</param>
    /// <returns>MA 树</returns>
    public static JxlModularTree Read(JxlTokenReader reader)
    {
        if (reader == null) throw new ArgumentNullException(nameof(reader));

        var tree = new JxlModularTree();
        tree.Nodes.Add(Node.Leaf(0));

        for (var i = 0; i < tree.Nodes.Count; i++)
        {
            var property = (Int32)reader.Read(1);
            if (property == 0)
            {
                tree.Nodes[i] = new Node
                {
                    Property = -1,
                    Predictor = (Int32)reader.Read(2),
                    Offset = JxlMath.UnpackSigned(reader.Read(3)),
                    MultiplierLog = (Int32)reader.Read(4),
                    MultiplierBits = (Int32)reader.Read(5),
                };

                continue;
            }

            if (tree.Nodes.Count + 2 > MaxNodes) throw new InvalidDataException($"JPEG XL MA 树节点数超过上限 {MaxNodes}。");

            var node = tree.Nodes[i];
            node.Property = property - 1;
            node.SplitValue = JxlMath.UnpackSigned(reader.Read(0));
            node.Left = tree.Nodes.Count;
            tree.Nodes.Add(Node.Leaf(0));
            node.Right = tree.Nodes.Count;
            tree.Nodes.Add(Node.Leaf(0));
        }

        return tree;
    }

    /// <summary>按梯度属性分裂生成平衡树</summary>
    /// <param name="cutoffs">属性 9（左 + 上 - 左上）的分裂阈值，须升序</param>
    /// <returns>MA 树</returns>
    public static JxlModularTree CreateGradientTree(IReadOnlyList<Int32> cutoffs)
    {
        if (cutoffs == null) throw new ArgumentNullException(nameof(cutoffs));

        var tree = new JxlModularTree();
        tree.Nodes.Add(Node.Leaf(5));

        var queue = new Queue<(Int32 Begin, Int32 End, Int32 Position)>();
        queue.Enqueue((0, cutoffs.Count, 0));
        while (queue.Count > 0)
        {
            var (begin, end, position) = queue.Dequeue();
            if (begin >= end) continue;

            var split = (begin + end) / 2;
            var node = tree.Nodes[position];
            node.Property = 9;
            node.SplitValue = cutoffs[split];

            node.Left = tree.Nodes.Count;
            tree.Nodes.Add(Node.Leaf(5));
            queue.Enqueue((split + 1, end, node.Left));

            node.Right = tree.Nodes.Count;
            tree.Nodes.Add(Node.Leaf(5));
            queue.Enqueue((begin, split, node.Right));
        }

        return tree;
    }

    /// <summary>按属性值找到叶子上下文编号</summary>
    /// <param name="value">属性 9 的取值</param>
    /// <returns>叶子编号</returns>
    public Int32 Lookup(Int32 value) => Lookup(value, out _);

    /// <summary>按属性值找到叶子上下文编号，并返回命中的叶子节点</summary>
    /// <param name="value">属性 9 的取值</param>
    /// <param name="leaf">命中的叶子节点</param>
    /// <returns>叶子编号</returns>
    public Int32 Lookup(Int32 value, out Node leaf)
    {
        var ids = _leafIds ??= BuildLeafIds();

        var index = 0;
        while (true)
        {
            var node = Nodes[index];
            if (node.IsLeaf)
            {
                leaf = node;

                return ids[index];
            }

            index = value > node.SplitValue ? node.Left : node.Right;
        }
    }

    /// <summary>按完整属性表找到叶子上下文编号与叶子节点</summary>
    /// <param name="properties">属性表，下标即属性编号</param>
    /// <param name="leaf">命中的叶子节点</param>
    /// <returns>叶子编号（即 token 上下文）</returns>
    public Int32 Lookup(Int32[] properties, out Node leaf)
    {
        if (properties == null) throw new ArgumentNullException(nameof(properties));

        var ids = _leafIds ??= BuildLeafIds();

        var index = 0;
        while (true)
        {
            var node = Nodes[index];
            if (node.IsLeaf)
            {
                leaf = node;

                return ids[index];
            }

            if (node.Property >= properties.Length) throw new InvalidDataException("JPEG XL MA 树属性越界。");

            index = properties[node.Property] > node.SplitValue ? node.Left : node.Right;
        }
    }

    /// <summary>节点总数，叶子数等于 (节点数 + 1) / 2</summary>
    public Int32 NodeCount => Nodes.Count;

    /// <summary>把整棵树写成 token 序列</summary>
    /// <param name="tokens">目标 token 列表</param>
    public void Tokenize(List<JxlToken> tokens)
    {
        if (tokens == null) throw new ArgumentNullException(nameof(tokens));

        foreach (var node in Nodes)
        {
            if (node.IsLeaf)
            {
                tokens.Add(new JxlToken(1, 0));
                tokens.Add(new JxlToken(2, (UInt32)node.Predictor));
                tokens.Add(new JxlToken(3, JxlMath.PackSigned(node.Offset)));
                tokens.Add(new JxlToken(4, (UInt32)node.MultiplierLog));
                tokens.Add(new JxlToken(5, (UInt32)node.MultiplierBits));
            }
            else
            {
                tokens.Add(new JxlToken(1, (UInt32)(node.Property + 1)));
                tokens.Add(new JxlToken(0, JxlMath.PackSigned(node.SplitValue)));
            }
        }
    }

    private Int32[] BuildLeafIds()
    {
        var ids = new Int32[Nodes.Count];
        var next = 0;
        for (var i = 0; i < Nodes.Count; i++) ids[i] = Nodes[i].IsLeaf ? next++ : -1;

        return ids;
    }
}
