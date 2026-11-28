namespace Port.IlFixture;

public readonly struct ImportedSample(int value)
{
    public int Value { get; } = value;
    public int Double() => Value * 2;
}
