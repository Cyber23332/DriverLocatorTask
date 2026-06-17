#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using NUnit.Framework;
using NUnit.Framework.Legacy;

namespace DriverLocatorTask
{
    // Модельки
    public class Driver
    {
        public int Id { get; set; }
        public int X { get; set; }
        public int Y { get; set; }

        public Driver(int id, int x, int y) => (Id, X, Y) = (id, x, y);
        public double SqDistTo(int x, int y)
        {
            int dx = X - x, dy = Y - y;
            return dx * dx + dy * dy;
        }
    }

    public class Order
    {
        public int X { get; set; }
        public int Y { get; set; }
        public Order(int x, int y) => (X, Y) = (x, y);
    }

    public interface IDriverFinder
    {
        List<Driver> FindClosest(Order order, int count);
    }

    // 1. Наивный — сортируем всё
    public class NaiveSorter : IDriverFinder
    {
        private readonly List<Driver> _all;
        public NaiveSorter(List<Driver> drivers) => _all = drivers;

        public List<Driver> FindClosest(Order order, int count)
        {
            if (_all.Count == 0) return new List<Driver>();
            return _all
                .OrderBy(d => d.SqDistTo(order.X, order.Y))
                .Take(count)
                .ToList();
        }
    }

    // 2. Куча самописная
    public class ManualHeapFinder : IDriverFinder
    {
        private readonly List<Driver> _drivers;

        public ManualHeapFinder(List<Driver> drivers) => _drivers = drivers;

        public List<Driver> FindClosest(Order order, int count)
        {
            if (_drivers.Count == 0 || count <= 0) return new List<Driver>();

            var heap = new MaxHeap<Driver>(count, (a, b) =>
                a.SqDistTo(order.X, order.Y).CompareTo(b.SqDistTo(order.X, order.Y)));

            foreach (var d in _drivers)
                heap.Insert(d);

            var result = new List<Driver>();
            while (heap.Count > 0)
                result.Add(heap.ExtractMax());
            result.Reverse();
            return result;
        }

        private class MaxHeap<T>
        {
            private readonly T[] _items;
            private readonly Comparison<T> _comparer;
            private int _size;

            public MaxHeap(int capacity, Comparison<T> comparer)
            {
                _items = new T[capacity + 1];
                _comparer = comparer;
                _size = 0;
            }

            public int Count => _size;

            public void Insert(T item)
            {
                if (_size < _items.Length - 1)
                {
                    _size++;
                    _items[_size] = item;
                    Swim(_size);
                }
                else if (_comparer(item, _items[1]) < 0)
                {
                    _items[1] = item;
                    Sink(1);
                }
            }

            public T ExtractMax()
            {
                if (_size == 0) throw new InvalidOperationException("Heap is empty");
                T max = _items[1];
                _items[1] = _items[_size];
                _size--;
                Sink(1);
                return max;
            }

            private void Swim(int k)
            {
                while (k > 1 && _comparer(_items[k / 2], _items[k]) < 0)
                {
                    Swap(k / 2, k);
                    k /= 2;
                }
            }

            private void Sink(int k)
            {
                while (2 * k <= _size)
                {
                    int j = 2 * k;
                    if (j < _size && _comparer(_items[j], _items[j + 1]) < 0) j++;
                    if (_comparer(_items[k], _items[j]) >= 0) break;
                    Swap(k, j);
                    k = j;
                }
            }

            private void Swap(int i, int j)
            {
                T temp = _items[i];
                _items[i] = _items[j];
                _items[j] = temp;
            }
        }
    }

    // 3. Поиск по сетке со спиралью
    public class SpiralGridFinder : IDriverFinder
    {
        private readonly int _cellSize;
        private readonly Dictionary<(int, int), List<Driver>> _grid;
        private readonly List<Driver> _allDrivers;

        public SpiralGridFinder(List<Driver> drivers, int cellSize = 10)
        {
            _cellSize = cellSize;
            _allDrivers = drivers;
            _grid = new Dictionary<(int, int), List<Driver>>();

            foreach (var d in drivers)
            {
                int cx = d.X / _cellSize;
                int cy = d.Y / _cellSize;
                var key = (cx, cy);
                if (!_grid.TryGetValue(key, out var list))
                    _grid[key] = list = new List<Driver>();
                list.Add(d);
            }
        }

        public List<Driver> FindClosest(Order order, int count)
        {
            if (_allDrivers.Count == 0 || count <= 0) return new List<Driver>();

            int cx = order.X / _cellSize;
            int cy = order.Y / _cellSize;

            var visited = new HashSet<(int, int)>();
            var candidates = new List<Driver>();

            int radius = 0;
            while (candidates.Count < count)
            {
                bool added = false;
                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        if (Math.Abs(dx) < radius && Math.Abs(dy) < radius) continue;
                        int nx = cx + dx, ny = cy + dy;
                        var key = (nx, ny);
                        if (visited.Contains(key)) continue;
                        visited.Add(key);

                        if (_grid.TryGetValue(key, out var cellDrivers))
                        {
                            candidates.AddRange(cellDrivers);
                            added = true;
                        }
                    }
                }

                if (!added && radius > Math.Max(cx, cy) + 2)
                    break;
                radius++;
            }

            if (candidates.Count < count && candidates.Count < _allDrivers.Count)
            {
                var existing = new HashSet<Driver>(candidates);
                foreach (var d in _allDrivers)
                    if (!existing.Contains(d))
                        candidates.Add(d);
            }

            return candidates
                .OrderBy(d => d.SqDistTo(order.X, order.Y))
                .Take(count)
                .ToList();
        }
    }

    // Хранилище
    public class DriverStore
    {
        private readonly Dictionary<int, Driver> _drivers = new Dictionary<int, Driver>();
        public List<Driver> All => _drivers.Values.ToList();

        public void AddOrUpdate(int id, int x, int y)
        {
            if (_drivers.TryGetValue(id, out var d))
            {
                d.X = x;
                d.Y = y;
            }
            else
                _drivers[id] = new Driver(id, x, y);
        }

        public IDriverFinder GetFinder(AlgorithmType type, int gridSize = 10)
        {
            var list = All;
            return type switch
            {
                AlgorithmType.Naive => new NaiveSorter(list),
                AlgorithmType.Heap => new ManualHeapFinder(list),
                AlgorithmType.Grid => new SpiralGridFinder(list, gridSize),
                _ => throw new ArgumentException("Unknown algorithm")
            };
        }
    }

    public enum AlgorithmType { Naive, Heap, Grid }

    // Бенчмарк
    [MemoryDiagnoser]
    public class FinderBenchmark
    {
        private DriverStore _store;
        private Order _order;
        private const int DriverCount = 10000;
        private const int MapSize = 1000;

        [GlobalSetup]
        public void Setup()
        {
            _store = new DriverStore();
            var rnd = new Random(42);
            for (int i = 0; i < DriverCount; i++)
                _store.AddOrUpdate(i, rnd.Next(0, MapSize), rnd.Next(0, MapSize));
            _order = new Order(rnd.Next(0, MapSize), rnd.Next(0, MapSize));
        }

        [Benchmark]
        public List<Driver> Naive() => _store.GetFinder(AlgorithmType.Naive).FindClosest(_order, 5);

        [Benchmark]
        public List<Driver> Heap() => _store.GetFinder(AlgorithmType.Heap).FindClosest(_order, 5);

        [Benchmark]
        public List<Driver> Grid() => _store.GetFinder(AlgorithmType.Grid, 20).FindClosest(_order, 5);
    }

    // Тесты
    [TestFixture]
    public class FinderTests
    {
        private DriverStore _store;
        private Order _order;

        [SetUp]
        public void Setup()
        {
            _store = new DriverStore();
            _store.AddOrUpdate(1, 0, 0);
            _store.AddOrUpdate(2, 10, 0);
            _store.AddOrUpdate(3, 5, 5);
            _store.AddOrUpdate(4, 2, 2);
            _store.AddOrUpdate(5, 8, 1);
            _store.AddOrUpdate(6, 100, 100);
            _order = new Order(3, 3);
        }

        private void AssertCorrect(List<Driver> result)
        {
            var expected = new[] { 4, 3, 1, 5, 2 };
            var actual = result.Select(d => d.Id).ToArray();
            CollectionAssert.AreEqual(expected, actual);
        }

        [Test]
        public void NaiveTest() => AssertCorrect(_store.GetFinder(AlgorithmType.Naive).FindClosest(_order, 5));

        [Test]
        public void HeapTest() => AssertCorrect(_store.GetFinder(AlgorithmType.Heap).FindClosest(_order, 5));

        [Test]
        public void GridTest() => AssertCorrect(_store.GetFinder(AlgorithmType.Grid, 10).FindClosest(_order, 5));

        [Test]
        public void AllAlgorithmsAgree()
        {
            var naive = _store.GetFinder(AlgorithmType.Naive).FindClosest(_order, 5).Select(d => d.Id).ToList();
            var heap = _store.GetFinder(AlgorithmType.Heap).FindClosest(_order, 5).Select(d => d.Id).ToList();
            var grid = _store.GetFinder(AlgorithmType.Grid, 10).FindClosest(_order, 5).Select(d => d.Id).ToList();
            CollectionAssert.AreEqual(naive, heap);
            CollectionAssert.AreEqual(naive, grid);
        }

        [Test]
        public void FewerDriversThanRequest()
        {
            var store = new DriverStore();
            store.AddOrUpdate(1, 0, 0);
            store.AddOrUpdate(2, 10, 10);
            var result = store.GetFinder(AlgorithmType.Naive).FindClosest(new Order(0, 0), 5);
            Assert.AreEqual(2, result.Count);
        }
    }

    class Program
    {
        static void Main(string[] args)
        {
            BenchmarkRunner.Run<FinderBenchmark>();
            
        }
    }
}