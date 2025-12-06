namespace CS2TestPlugin
{
    public static class ListExtensions
    {
        public static List<T> AddRangeWithReturn<T>(this List<T> list, IEnumerable<T> collection)
        {
            list.AddRange(collection);
            return list;
        }
    }
}
