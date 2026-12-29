using System;
using System.Runtime.CompilerServices;
using UnturnedDat.Data.Files;
using UnturnedDat.Data.Types;
using UnturnedDat.Data.Utility;

#pragma warning disable CS8500 // This takes the address of, gets the size of, or declares a pointer to a managed type

namespace UnturnedDat.Data.Values.Expressions;


internal struct ExpressionEvaluator
{
    private readonly IFunctionExpressionNode _root;
    private readonly IExpressionFunction _func;
    private int _arg;

    internal ExpressionEvaluator(IFunctionExpressionNode root, int arg = -1)
    {
        _root = root;
        _func = root.Function;
        _arg = arg;
    }

    public bool Evaluate<TIdealOut, TVisitor>(ref TVisitor resultVisitor, ref FileEvaluationContext ctx)
        where TIdealOut : IEquatable<TIdealOut>
        where TVisitor : IGenericVisitor
    {
        TVisitor fVisitor = resultVisitor;
        bool r = EvaluateUnsafe<TIdealOut, TVisitor>(ref fVisitor, concreteOnly: false, ref ctx);
        resultVisitor = fVisitor;
        return r;
    }

    public bool EvaluateConcrete<TIdealOut, TVisitor>(ref TVisitor resultVisitor)
        where TIdealOut : IEquatable<TIdealOut>
        where TVisitor : IGenericVisitor
    {
        TVisitor fVisitor = resultVisitor;
        bool r = EvaluateUnsafe<TIdealOut, TVisitor>(ref fVisitor, concreteOnly: true, ref Unsafe.NullRef<FileEvaluationContext>());
        resultVisitor = fVisitor;
        return r;
    }

    public unsafe bool EvaluateUnsafe<TIdealOut, TVisitor>(ref TVisitor resultVisitor, bool concreteOnly, ref FileEvaluationContext ctx)
        where TIdealOut : IEquatable<TIdealOut>
        where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        if (_root.Count <= 0)
        {
            return _func.Evaluate<TIdealOut, TVisitor>(ref resultVisitor);
        }

        _arg = 0;

#if __USE_REF_STRUCTS
        scoped
#endif
            Arg0Eval<TIdealOut, TVisitor> v;
        v.WasSuccessful = false;
        v.ConcreteOnly = concreteOnly;
#if __USE_REF_STRUCTS
        v.EvalCtx = ref ctx;
        v.Evaluator = ref this;
#else
        v.EvalCtx = ctx;
        v.Evaluator = this;
#endif

        fixed (TVisitor* resultVisitorPtr = &resultVisitor)
        {
            v.ResultVisitor = resultVisitorPtr;
            EvaluateArgument(ref v, concreteOnly, ref ctx);
        }

#if __USE_REF_STRUCTS
        this = v.Evaluator;
        ctx = v.EvalCtx;
#endif

        return v.WasSuccessful;
    }

    private unsafe bool EvaluateArgument<TArgVisitor>(ref TArgVisitor argVisitor, bool concreteOnly, ref FileEvaluationContext ctx)
        where TArgVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        switch (_root[_arg])
        {
            case IFunctionExpressionNode function:
                IType? idealType = _func.GetIdealArgumentType(_arg);
                if (idealType is NumericAnyType or null)
                {
                    ExpressionEvaluator evaluator = new ExpressionEvaluator(function);
                    return evaluator.EvaluateUnsafe<double, TArgVisitor>(ref argVisitor, concreteOnly, ref ctx);
                }

#if __USE_REF_STRUCTS
                scoped 
#endif
                    TypeEvaluateVisitor<TArgVisitor> evalVisitor;
                evalVisitor.Function = function;
                evalVisitor.ConcreteOnly = concreteOnly;
                evalVisitor.Visited = false;
#if __USE_REF_STRUCTS
                evalVisitor.EvalCtx = ref ctx;
#else
                evalVisitor.EvalCtx = ctx;
#endif
                fixed (TArgVisitor* argVisitorPtr = &argVisitor)
                {
                    evalVisitor.Visitor = argVisitorPtr;
                    idealType.Visit(ref evalVisitor);
                }

                ctx = evalVisitor.EvalCtx;

                return evalVisitor.Visited;

            case IValueExpressionNode simpleValue:
                return concreteOnly
                    ? simpleValue.VisitConcreteValueGenericUnsafe(ref argVisitor)
                    : simpleValue.VisitValueGenericUnsafe(ref argVisitor, ref ctx);

            case IPropertyReferenceExpressionNode propRef:
                if (concreteOnly)
                    return false;

                return propRef.Value.VisitValueGenericUnsafe(ref argVisitor, ref ctx);

            case IDataRefExpressionNode dataRef:
                if (concreteOnly)
                    return false;

                return dataRef.DataRef.VisitValueGenericUnsafe(ref argVisitor, ref ctx);
        }

        return false;
    }

    private unsafe
#if __USE_REF_STRUCTS
        ref
#endif
        struct TypeEvaluateVisitor<TVisitor> : ITypeVisitor
        where TVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public IFunctionExpressionNode Function;
        public TVisitor* Visitor;
#if __USE_REF_STRUCTS
        public ref FileEvaluationContext EvalCtx;
#else
        public FileEvaluationContext EvalCtx;
#endif
        public bool ConcreteOnly;
        public bool Visited;

        public void Accept<TValue>(IType<TValue> type) where TValue : IEquatable<TValue>
        {
            ExpressionEvaluator evaluator = new ExpressionEvaluator(Function);
            Visited = evaluator.EvaluateUnsafe<TValue, TVisitor>(ref Unsafe.AsRef<TVisitor>(Visitor), ConcreteOnly, ref EvalCtx);
        }
    }

    private unsafe
#if __USE_REF_STRUCTS
        ref
#endif
        struct Arg0Eval<TIdealOut, TResultVisitor> : IGenericVisitor
        where TIdealOut : IEquatable<TIdealOut>
        where TResultVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
        public ref ExpressionEvaluator Evaluator;
        public ref FileEvaluationContext EvalCtx;
#else
        public ExpressionEvaluator Evaluator;
        public FileEvaluationContext EvalCtx;
#endif
        public bool ConcreteOnly;
        public bool WasSuccessful;

        public void Accept<T>(T? value) where T : IEquatable<T>
        {
            ReducerVisitor rv;
            rv.ResultVisitor = ResultVisitor;
            rv.WasSuccessful = false;
#if __USE_REF_STRUCTS
            rv.Evaluator = ref Evaluator;
            rv.EvalCtx = ref EvalCtx;
#else
            rv.Evaluator = Evaluator;
            rv.EvalCtx = EvalCtx;
#endif
            rv.ConcreteOnly = ConcreteOnly;

            if (!Evaluator._root.Function.ReduceToKnownTypes
                || MathMatrix.IsValidMathExpressionInputType<T>()
                || !MathMatrix.TryReduce(value!, ref rv))
            {
                rv.Accept(value);
#if !__USE_REF_STRUCTS
                Evaluator = rv.Evaluator;
                EvalCtx = rv.EvalCtx;
#endif
            }

            WasSuccessful = rv.WasSuccessful;
        }

        private
#if __USE_REF_STRUCTS
            ref
#endif
            struct ReducerVisitor : IGenericVisitor
        {
            public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
            public ref ExpressionEvaluator Evaluator;
            public ref FileEvaluationContext EvalCtx;
#else
            public ExpressionEvaluator Evaluator;
            public FileEvaluationContext EvalCtx;
#endif
            public bool WasSuccessful;
            public bool ConcreteOnly;

            public void Accept<T>(T? value) where T : IEquatable<T>
            {
                if (Evaluator._root.Count == 1)
                {
                    WasSuccessful = Evaluator._func.Evaluate<T, TIdealOut, TResultVisitor>(value!, ref Unsafe.AsRef<TResultVisitor>(ResultVisitor));
                    return;
                }

                Evaluator._arg = 1;

                Arg1Eval<T, TIdealOut, TResultVisitor> v;

#if __USE_REF_STRUCTS
                v.EvalCtx = ref EvalCtx;
                v.Evaluator = ref Evaluator;
#else
                v.Evaluator = Evaluator;
                v.EvalCtx = EvalCtx;
#endif
                v.ResultVisitor = ResultVisitor;
                v.WasSuccessful = false;
                v.ConcreteOnly = ConcreteOnly;
                v.Arg0 = value;

                Evaluator.EvaluateArgument(ref v, ConcreteOnly, ref EvalCtx);
#if !__USE_REF_STRUCTS
                Evaluator = v.Evaluator;
                EvalCtx = v.EvalCtx;
#endif
                WasSuccessful = v.WasSuccessful;

            }
        }
    }

    private unsafe
#if __USE_REF_STRUCTS
        ref
#endif
        struct Arg1Eval<TArg0, TIdealOut, TResultVisitor> : IGenericVisitor
        where TArg0 : IEquatable<TArg0>
        where TIdealOut : IEquatable<TIdealOut>
        where TResultVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public TArg0? Arg0;
        public bool WasSuccessful;
        public bool ConcreteOnly;

        public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
        public ref ExpressionEvaluator Evaluator;
        public ref FileEvaluationContext EvalCtx;
#else
        public ExpressionEvaluator Evaluator;
        public FileEvaluationContext EvalCtx;
#endif

        public void Accept<T>(T? value) where T : IEquatable<T>
        {
            ReducerVisitor rv;
            rv.ResultVisitor = ResultVisitor;
            rv.WasSuccessful = false;
#if __USE_REF_STRUCTS
            rv.Evaluator = ref Evaluator;
            rv.EvalCtx = ref EvalCtx;
#else
            rv.Evaluator = Evaluator;
            rv.EvalCtx = EvalCtx;
#endif
            rv.ConcreteOnly = ConcreteOnly;
            rv.Arg0 = Arg0;

            if (!Evaluator._root.Function.ReduceToKnownTypes
                || MathMatrix.IsValidMathExpressionInputType<T>()
                || !MathMatrix.TryReduce(value!, ref rv))
            {
                rv.Accept(value);
#if !__USE_REF_STRUCTS
                Evaluator = rv.Evaluator;
                EvalCtx = rv.EvalCtx;
#endif
            }

            WasSuccessful = rv.WasSuccessful;
        }

        private
#if __USE_REF_STRUCTS
            ref
#endif
            struct ReducerVisitor : IGenericVisitor
        {
            public TArg0? Arg0;
            public bool WasSuccessful;
            public bool ConcreteOnly;
            public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
            public ref ExpressionEvaluator Evaluator;
            public ref FileEvaluationContext EvalCtx;
#else
            public ExpressionEvaluator Evaluator;
            public FileEvaluationContext EvalCtx;
#endif

            public void Accept<T>(T? value) where T : IEquatable<T>
            {
                if (Evaluator._root.Count == 2)
                {
                    WasSuccessful = Evaluator._func.Evaluate<TArg0, T, TIdealOut, TResultVisitor>(
                        Arg0!, value!, ref Unsafe.AsRef<TResultVisitor>(ResultVisitor)
                    );
                    return;
                }

                Evaluator._arg = 2;

                Arg2Eval<TArg0, T, TIdealOut, TResultVisitor> v;
                v.ResultVisitor = ResultVisitor;
                v.WasSuccessful = false;
#if __USE_REF_STRUCTS
                v.Evaluator = ref Evaluator;
#else
                v.Evaluator = Evaluator;
#endif
                v.Arg0 = Arg0;
                v.Arg1 = value;

                Evaluator.EvaluateArgument(ref v, ConcreteOnly, ref EvalCtx);
#if !__USE_REF_STRUCTS
                Evaluator = v.Evaluator;
#endif
                WasSuccessful = v.WasSuccessful;
            }
        }
    }

    private unsafe
#if __USE_REF_STRUCTS
        ref
#endif
        struct Arg2Eval<TArg0, TArg1, TIdealOut, TResultVisitor> : IGenericVisitor
        where TArg0 : IEquatable<TArg0>
        where TArg1 : IEquatable<TArg1>
        where TIdealOut : IEquatable<TIdealOut>
        where TResultVisitor : IGenericVisitor
#if __USE_REF_STRUCTS
        , allows ref struct
#endif
    {
        public TArg0? Arg0;
        public TArg1? Arg1;
        public bool WasSuccessful;

        public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
        public ref ExpressionEvaluator Evaluator;
#else
        public ExpressionEvaluator Evaluator;
#endif

        public void Accept<T>(T? value) where T : IEquatable<T>
        {
            ReducerVisitor rv;
            rv.ResultVisitor = ResultVisitor;
            rv.WasSuccessful = false;
#if __USE_REF_STRUCTS
            rv.Evaluator = ref Evaluator;
#else
            rv.Evaluator = Evaluator;
#endif
            rv.Arg0 = Arg0;
            rv.Arg1 = Arg1;

            if (!Evaluator._root.Function.ReduceToKnownTypes
                || MathMatrix.IsValidMathExpressionInputType<T>()
                || !MathMatrix.TryReduce(value!, ref rv))
            {
                rv.Accept(value);
#if !__USE_REF_STRUCTS
                Evaluator = rv.Evaluator;
#endif
            }

            WasSuccessful = rv.WasSuccessful;
        }

        private
#if __USE_REF_STRUCTS
            ref
#endif
            struct ReducerVisitor : IGenericVisitor
        {
            public TArg0? Arg0;
            public TArg1? Arg1;
            public bool WasSuccessful;

            public TResultVisitor* ResultVisitor;
#if __USE_REF_STRUCTS
            public ref ExpressionEvaluator Evaluator;
#else
            public ExpressionEvaluator Evaluator;
#endif

            public void Accept<T>(T? value) where T : IEquatable<T>
            {
                if (Evaluator._root.Count != 3)
                    throw new FormatException($"Too many arguments supplied for function \"{Evaluator._func.FunctionName}\".");

                WasSuccessful = Evaluator._func.Evaluate<TArg0, TArg1, T, TIdealOut, TResultVisitor>(
                    Arg0!, Arg1!, value!, ref Unsafe.AsRef<TResultVisitor>(ResultVisitor)
                );
            }
        }
    }
}