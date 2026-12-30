using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TECS.Result;

namespace TECS
{
    public interface ISparseSet
    {
        int Size { get; }
        void Remove(Entity entity);
        bool Contains(Entity entity);
        List<Entity> GetEntities();

        int[][] GetSparseSet();
    }

    public class SparseSet<T> : ISparseSet
    {
        // A page must be a power of 2 for the bitwise operations to work correctly.
        public const int PAGE_SHIFT = 12;
        private const int PAGE_SIZE = 1 << PAGE_SHIFT;
        public const int PAGE_MASK = PAGE_SIZE - 1;

        List<T> dense;
        List<Tick> ticks;
        List<Entity> denseEntities;
        int[][] sparse;
        private static readonly bool isTag =
            typeof(T)
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Length == 0;

        public int Size => denseEntities.Count;

        public SparseSet(int size)
        {
            dense = !isTag ? new List<T>(size) : new List<T>(0);
            ticks = !isTag ? new List<Tick>(size) : new List<Tick>(0);
            denseEntities = new List<Entity>(size);

            int numPages = (size + PAGE_SIZE - 1) >> PAGE_SHIFT;
            sparse = new int[numPages][];
        }

        public void Add(Entity entity, T data, Tick currentTick)
        {
            int pageIndex = entity.Id >> PAGE_SHIFT;
            int pageOffset = entity.Id & PAGE_MASK;

            if (pageIndex >= sparse.Length)
            {
                int newNumPages = Math.Max(pageIndex + 1, Math.Max(4, sparse.Length * 2));
                Array.Resize(ref sparse, newNumPages);
            }
            int[] page = sparse[pageIndex];
            if (page is null)
            {
                page = new int[PAGE_SIZE];
                Array.Fill(page, -1);
                sparse[pageIndex] = page;
            }
            int existingPage = page[pageOffset];
            if (existingPage != -1)
            {
                if (!isTag)
                {
                    dense[existingPage] = data;
                    ticks[existingPage] = currentTick;
                }
                return;
            }

            if (!isTag)
            {
                dense.Add(data);
                ticks.Add(currentTick);
            }
            int newDenseIndex = denseEntities.Count;
            denseEntities.Add(entity);
            page[pageOffset] = newDenseIndex;
        }

        public void Remove(Entity entity)
        {
            int pageIndex = entity.Id >> PAGE_SHIFT;
            if ((uint)pageIndex >= (uint)sparse.Length) return;

            var page = sparse[pageIndex];
            if (page is null) return;

            int pageOffset = entity.Id & PAGE_MASK;
            int denseId = page[pageOffset];
            if (denseId == -1) return;

            int lastIndex = denseEntities.Count - 1;
            if (denseId != lastIndex)
            {
                Entity lastEntity = denseEntities[lastIndex];
                denseEntities[denseId] = lastEntity;

                if (!isTag)
                {
                    dense[denseId] = dense[lastIndex];
                    ticks[denseId] = ticks[lastIndex];
                }

                sparse[lastEntity.Id >> PAGE_SHIFT][lastEntity.Id & PAGE_MASK] = denseId;
            }
            if (!isTag)
            {
                dense.RemoveAt(lastIndex);
                ticks.RemoveAt(lastIndex);
            }

            denseEntities.RemoveAt(lastIndex);

            page[pageOffset] = -1;
        }

        /*
        public ref T GetValue(Entity entity){
            int index = sparse[entity.Id];
            return ref CollectionsMarshal.AsSpan(dense)[index];
        }
        */
        public OptionMut<T> GetValue(Entity entity, Tick currentTick)
        {
            int pageIndex = entity.Id >> PAGE_SHIFT;
            int pageOffset = entity.Id & PAGE_MASK;
            if (pageIndex >= sparse.Length || sparse[pageIndex] == null)
                return OptionMut<T>.None();

            int index = sparse[pageIndex][pageOffset];
            if (index == -1)
                return OptionMut<T>.None();
            if (denseEntities[index].Version != entity.Version)
                return OptionMut<T>.None();
            ticks[index] = currentTick;
            return new OptionMut<T>(ref CollectionsMarshal.AsSpan(dense)[index]);
        }

        public Option<T> GetReadonlyValue(Entity entity)
        {
            int pageIndex = entity.Id >> PAGE_SHIFT;
            int pageOffset = entity.Id & PAGE_MASK;
            if (pageIndex >= sparse.Length || sparse[pageIndex] == null)
                return Option<T>.None();

            int index = sparse[pageIndex][pageOffset];
            if (index == -1)
                return Option<T>.None();
            if (denseEntities[index].Version != entity.Version)
                return Option<T>.None();
            return new Option<T>(ref CollectionsMarshal.AsSpan(dense)[index]);
        }

        public List<T> GetDense()
        {
            return dense;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(Entity entity)
        {
            int pageIndex = entity.Id >> PAGE_SHIFT;
            int pageOffset = entity.Id & PAGE_MASK;
            return pageIndex < sparse.Length
                && sparse[pageIndex] != null
                && sparse[pageIndex][pageOffset] != -1
                && entity.Version == denseEntities[sparse[pageIndex][pageOffset]].Version;
        }

        public List<Entity> GetEntities()
        {
            return denseEntities;
        }

        public void SetAllTick(Tick tick)
        {
            var s = CollectionsMarshal.AsSpan(ticks);
            s.Fill(tick);
        }

        public Span<Tick> GetLastTicks() => CollectionsMarshal.AsSpan(ticks);

        public int[][] GetSparseSet() => sparse;
    }
}
