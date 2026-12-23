using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 컴파일된 IL에서 호출 관계를 따라가는 시험 도구 (#246 완료 조건 "금지 서비스 호출 0").
    /// 소스의 이름을 찾는 대신 실제 호출 명령을 읽는다. 람다·메서드 그룹(ldftn), 정적 초기화, 가상 호출의 모든 재정의, 만든 객체의 가상 메서드(반복자 포함)를
    /// 호출된 것으로 본다. 그래서 실제보다 넓게 잡으며, 조건 분기로 막힌 호출도 도달 가능으로 센다.
    /// </summary>
    internal sealed class OfficialCallGraph
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);

        readonly HashSet<Assembly> _scope;
        readonly Type[] _types;
        readonly Dictionary<MethodBase, MethodBase> _from = new Dictionary<MethodBase, MethodBase>();
        readonly Queue<MethodBase> _queue = new Queue<MethodBase>();
        readonly HashSet<Type> _created = new HashSet<Type>();
        readonly Dictionary<MethodBase, List<MethodBase>> _overrides = new Dictionary<MethodBase, List<MethodBase>>();

        public int MethodCount => _from.Count;

        public OfficialCallGraph(params Assembly[] scope)
        {
            _scope = new HashSet<Assembly>(scope);
            _types = scope.SelectMany(a => a.GetTypes()).ToArray();
            foreach (var type in _types.Where(t => !t.IsInterface))
            {
                foreach (var m in type.GetMethods(All).Where(m => m.IsVirtual))
                    if (m.GetBaseDefinition() != m) AddOverride(m.GetBaseDefinition(), m);
                foreach (var i in type.GetInterfaces().Where(i => _scope.Contains(i.Assembly) && !type.ContainsGenericParameters))
                {
                    var map = type.GetInterfaceMap(i);
                    for (int k = 0; k < map.InterfaceMethods.Length; k++) AddOverride(map.InterfaceMethods[k], map.TargetMethods[k]);
                }
            }
        }

        void AddOverride(MethodBase declared, MethodBase actual)
        {
            if (declared == null || actual == null) return;
            if (!_overrides.TryGetValue(Key(declared), out var list)) _overrides[Key(declared)] = list = new List<MethodBase>();
            list.Add(actual);
        }

        static MethodBase Key(MethodBase m)
        {
            if (m is MethodInfo info && info.IsGenericMethod) m = info.GetGenericMethodDefinition();
            if (m.DeclaringType != null && m.DeclaringType.IsGenericType && !m.DeclaringType.IsGenericTypeDefinition)
                m = MethodBase.GetMethodFromHandle(m.MethodHandle, m.DeclaringType.GetGenericTypeDefinition().TypeHandle);
            return m;
        }

        /// <summary>이 형식들의 모든 메서드에서 출발한다.</summary>
        public OfficialCallGraph Walk(params Type[] roots)
        {
            foreach (var root in roots) AddAll(root, null);
            while (_queue.Count > 0) Visit(_queue.Dequeue());
            return this;
        }

        void AddAll(Type type, MethodBase from)
        {
            foreach (var m in type.GetMethods(All)) Add(m, from);
            foreach (var c in type.GetConstructors(All)) Add(c, from);
        }

        void Add(MethodBase method, MethodBase from)
        {
            if (method == null || method.DeclaringType == null || !_scope.Contains(method.DeclaringType.Assembly)) return;
            method = Key(method);
            if (_from.ContainsKey(method)) return;
            _from[method] = from;
            _queue.Enqueue(method);
            Touch(method.DeclaringType, method);
            if (_overrides.TryGetValue(method, out var list)) foreach (var m in list) Add(m, method);
        }

        void Touch(Type type, MethodBase from)
        {
            if (type != null && _scope.Contains(type.Assembly) && type.TypeInitializer != null) Add(type.TypeInitializer, from);
        }

        void Create(Type type, MethodBase from)
        {
            if (type == null || type.IsGenericParameter || !_scope.Contains(type.Assembly)) return;
            if (type.IsGenericType) type = type.GetGenericTypeDefinition();
            if (!_created.Add(type)) return;
            foreach (var m in type.GetMethods(All).Where(m => m.IsVirtual)) Add(m, from);
        }

        void Visit(MethodBase method)
        {
            foreach (var member in Members(method))
            {
                if (member is MethodBase called)
                {
                    Add(called, method);
                    if (called is ConstructorInfo) Create(called.DeclaringType, method);
                    // AddComponent<T>()처럼 형식 인자로만 넘어간 화면은 Unity가 메서드를 부른다
                    if (called.IsGenericMethod)
                        foreach (var t in called.GetGenericArguments().Where(t => !t.IsGenericParameter && _scope.Contains(t.Assembly) && IsUnityObject(t)))
                            AddAll(t, method);
                }
                else if (member is FieldInfo field && field.IsStatic) Touch(field.DeclaringType, method);
            }
        }

        static bool IsUnityObject(Type type)
        {
            for (var t = type; t != null; t = t.BaseType) if (t.FullName == "UnityEngine.MonoBehaviour") return true;
            return false;
        }

        /// <summary>이 메서드의 IL이 부르거나 읽는 멤버.</summary>
        public static IEnumerable<MemberInfo> Members(MethodBase method)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) yield break;
            var typeArgs = method.DeclaringType != null && method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
            var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
            for (int i = 0; i < il.Length;)
            {
                short value = il[i++];
                if (value == 0xFE) value = unchecked((short)(0xFE00 | il[i++]));
                var code = Codes[value];
                int size = 4;
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch: size = 4 + 4 * BitConverter.ToInt32(il, i); break;
                    case OperandType.InlineMethod: case OperandType.InlineField: case OperandType.InlineTok:
                        var member = method.Module.ResolveMember(BitConverter.ToInt32(il, i), typeArgs, methodArgs);
                        if (member != null) yield return member;
                        break;
                }
                i += size;
            }
        }

        /// <summary>
        /// 도달한 메서드 중 이 형식(중첩 형식 포함)에 속한 것과 그 경로. 금지 형식 안에서 다시 부른 것은 빼고 처음 들어간 곳만 낸다.
        /// </summary>
        public string[] EntriesInto(params Type[] targets) => _from.Where(p => Owner(p.Key, targets) != null && (p.Value == null || Owner(p.Value, targets) == null))
            .Select(p => Path(p.Key)).OrderBy(s => s, StringComparer.Ordinal).ToArray();

        static Type Owner(MethodBase method, Type[] targets)
        {
            for (var t = method.DeclaringType; t != null; t = t.DeclaringType) if (targets.Contains(t)) return t;
            return null;
        }

        string Path(MethodBase method)
        {
            var path = new List<string>();
            for (var m = method; m != null; m = _from[m]) path.Add(m.DeclaringType.Name + "." + m.Name);
            path.Reverse();
            return string.Join(" → ", path);
        }
    }
}
