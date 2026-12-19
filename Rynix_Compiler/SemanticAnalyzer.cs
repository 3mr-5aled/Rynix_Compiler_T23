using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Rynix_Compiler
{

    public class Symbol
    {
        public string Name;
        public string Type;
        public string Kind;
        public string Scope;
        public bool IsConstant;
        public List<string> ParameterTypes = new List<string>();
        public bool IsCallable => Kind == "function" || Kind == "method" || Kind == "constructor";

        public Symbol(string name, string type, string kind, string scope)
        {
            Name = name;
            Type = type;
            Kind = kind;
            Scope = scope;
        }
    }

    public class SymbolTable
    {
        public List<Symbol> Symbols =new List<Symbol>();

        public bool Exists(string name, string CurrentScope)
        {
            return Symbols.Any(s => s.Name ==name && s.Scope ==CurrentScope);
        }

        public void Add(Symbol symbol)
        {
            Symbols.Add(symbol);
        }

        public Symbol Lookup(string name, string CurrentScope)
        {
            return Symbols.FirstOrDefault(s => s.Name ==name && s.Scope ==CurrentScope);
        }
    }

    class ChainOp
    {
        public string Kind;
        public Node Arg;
        public ChainOp(string kind, Node arg)
        { 
            Kind = kind;
            Arg = arg;
        }
    }

    public class SemanticAnalyzer
    {
        public SymbolTable symbolTable = new SymbolTable();

        public string CurrentScope = "Global";
        int forcounter;

        const string UNKNOWN = "Unknown";
        static readonly string[] errorTypes = { "","Duplicate declaration", "Undeclared identifier",
            "Assignment type", "Expression type","Input/Output", "Condition", "Function declaration", 
            "Function arguments", "Scope" };

        List<string> scopes = new List<string>();
        Dictionary<Node, Symbol> declared = new Dictionary<Node, Symbol>();
        Symbol currentFunction;
        int loopDepth;
        int blockCounter;
        string ioContext;

        public void StartSemanticAnalysis(Node root)
        {
            symbolTable = new SymbolTable();
            declared.Clear();
            scopes.Clear();
            currentFunction = null;
            loopDepth = 0;
            forcounter = 0;
            blockCounter = 0;
            ioContext = null;
            PushScope("Global");

            List<Node> items = TopLevelItems(Child(Child(root, 0), 0));

            foreach (Node item in items)
            {
                if (item.Name == "ClassDecl")
                {
                    string name = Lexeme(Child(item,1));
                    Symbol c = Declare(name,name,"class");
                    if (symbolTable.Symbols.Contains(c))
                        declared[item] = c;
                }
            }

            foreach (Node item in items)
                DeclareSignatures(item);

            foreach (Node item in items)
                Analyze(item);
        }

        public Node find_child(Node node, string name)
        {
            if (node == null) return null;
            foreach (Node child in node.Children)
            {
                if (child != null && name == child.Name)
                {
                    return child;
                }
            }
            return null;
        }

        public Symbol Lookupsympol(string name, string CurrentScope)
        {

            if (scopes.Count > 0 && CurrentScope == this.CurrentScope)
            {
                for (int i = scopes.Count - 1; i >= 0; i--)
                {
                    Symbol s = symbolTable.Lookup(name, scopes[i]);
                    if (s != null) return s;
                }
                return null;
            }

            string scope = CurrentScope;
            while (true)
            {
                Symbol found = symbolTable.Symbols.FirstOrDefault(s => s.Name == name && s.Scope == scope);
                if (found != null) return found;

                int dot = scope.LastIndexOf('.');
                if (dot < 0) break;
                scope = scope.Substring(0, dot);
            }
            return symbolTable.Symbols.FirstOrDefault(s => s.Name == name && s.Scope == "Global");
        }

        void collectnodes(Node node, string name, List<Node> nodes)
        {
            if (node == null)
                return;

            if (node.Name == name)
                nodes.Add(node);

            foreach (Node child in node.Children)
                collectnodes(child, name, nodes);
        }

        List<Node> TopLevelItems(Node d) //d declration
        {
            List<Node> items = new List<Node>();
            while (d != null && d.Children.Count > 0)
            {
                Node first = Child(d, 0);
                Node next = Child(d, 1);
                if (Name(first) == "Fun")
                {
                    items.Add(next);
                    d = Child(next, 7);
                }
                else
                {
                    items.Add(first);
                    d = next;
                }
            }
            items.RemoveAll(n => n == null);
            return items;
        }

        void DeclareSignatures(Node item)
        {
            if (item.Name == "DeclTail")
            {
                if (Name(Child(item, 0)) == "Main")
                    declared[item] = DeclareCallable("main", "function", "Void", null);
                else
                    declared[item] = DeclareCallable(Lexeme(Child(item, 0)), "function", ReturnTypeOf(Child(item, 5)), Child(item, 2));
            }
            else if (item.Name == "ClassDecl" && declared.ContainsKey(item))
            {
                string className = Lexeme(Child(item, 1));
                PushScope(className);
                foreach (Node member in Items(Child(item, 3)))
                {
                    Node m = Child(member, 0);
                    if (Name(m) == "VarDecl")
                    {
                        bool isVal; string name; Node typeNode, valueNode;
                        SplitVarDecl(m, out isVal, out name, out typeNode, out valueNode);
                        Symbol f = Declare(name, typeNode == null ? UNKNOWN : TypeOf(typeNode, 2), "field");
                        f.IsConstant = isVal;
                        declared[m] = f;
                    }
                    else if (Name(m) == "FunctionDecl")
                        declared[m] = DeclareCallable(Lexeme(Child(m, 1)), "method", ReturnTypeOf(Child(m, 6)), Child(m, 3));
                    else if (Name(m) == "Constructor")
                        declared[m] = DeclareCallable("init", "constructor", className, Child(m, 2));
                }
                PopScope();
            }
        }

        Symbol DeclareCallable(string name, string kind, string returnType, Node parameters)
        {
            Symbol f = Declare(name, returnType, kind);
            foreach (Node p in Items(parameters))
                f.ParameterTypes.Add(TypeOf(Child(p, 2), 7));
            return f;
        }

        void analyzeparameters(Node node, Symbol owner = null)
        {
            if (node == null)
                return;

            List<Node> ps = Items(node);
            for (int i = 0; i < ps.Count; i++)
            {
                Node p = ps[i];
                Node namenode = find_child(p, "Identifier");
                Node typenode = find_child(p, "Datatype");
                if (namenode == null || typenode == null) continue;

                string pname = namenode.lexeme;
                string ptype = (owner != null && i < owner.ParameterTypes.Count)
                    ? owner.ParameterTypes[i]
                    : TypeOf(typenode, 7);

                Declare(pname, ptype, "parameter", 7);
            }
        }

        void analyzefunction(Symbol fn, Node parameters, Node block)
        {
            string scope = CurrentScope == "Global" ? fn.Name : CurrentScope + "." + fn.Name;
            if (!symbolTable.Symbols.Contains(fn)) scope += "#duplicate";

            currentFunction = fn;
            PushScope(scope);

            analyzeparameters(parameters, fn);
            AnalyzeStatements(Child(block, 1));

            if (fn.Kind != "constructor" && fn.Type != "Void" && fn.Type != UNKNOWN && !Returns(Child(block, 1)))
                Error(7, $"Function '{fn.Name}' must return a value of type {fn.Type} on every path");

            PopScope();
            currentFunction = null;
        }

        bool Returns(Node statements)
        {
            foreach (Node st in Items(statements))
            {
                Node c = Child(st, 0);
                if (Name(c) == "ReturnStatement") return true;
                Node elsePart = Name(c) == "IfStatement" ? Child(c, 3) : null;
                if (elsePart != null && Returns(Child(Child(c, 2), 1)) && Returns(Child(Child(elsePart, 1), 1)))
                    return true;
            }
            return false;
        }

        void analyzevariable(Node node, Symbol field = null)
        {
            bool isVal; string name; Node typeNode, valueNode;
            SplitVarDecl(node, out isVal, out name, out typeNode, out valueNode);

            string declType = typeNode == null ? null : (field != null ? field.Type : TypeOf(typeNode, 2));

            string valueType = valueNode == null ? null : AssignValueType(valueNode, declType, "'" + name + "'");

            if (declType != null && valueType != null)
                CheckAssign(declType, valueType, "'" + name + "'", IsInput(valueNode) ? 5 : 3);

            string type = declType ?? InferType(name, valueType);
            if (field != null)
            {
                if (declType == null) field.Type = type;
                return;
            }

            string kind = isVal ? "constant" : IsClassType(type) ? "object" : "variable";
            Declare(name, type, kind).IsConstant = isVal;
        }

        void analyzeclass(Node node)
        {
            PushScope(Lexeme(Child(node, 1)));
            foreach (Node member in Items(Child(node, 3)))
            {
                Node m = Child(member, 0);
                if (m == null || !declared.ContainsKey(m)) continue;
                if (m.Name == "VarDecl") analyzevariable(m, declared[m]);
                else if (m.Name == "FunctionDecl") analyzemethod(m, declared[m]);
                else if (m.Name == "Constructor") analyzeconstructor(m, declared[m]);
            }
            PopScope();
        }

        void analyzemethod(Node node, Symbol fn)
        {
            analyzefunction(fn, Child(node, 3), Child(node, 7));
        }

        void analyzeconstructor(Node node, Symbol ctor)
        {
            analyzefunction(ctor, Child(node, 2), Child(node, 4));
        }

        void analyzefor(Node node)
        {
            Node fname = Child(node, 1);
            Node iter = Child(node, 3);
            string from = ExprType(Child(iter, 0));
            Node range = Child(iter, 1);
            string loopType;

            if (range != null)
            {
                string to = ExprType(Child(range, 1));
                if ((from != "Int" && from != UNKNOWN) || (to != "Int" && to != UNKNOWN))
                    Error(6, $"Range bounds must be Int, but found {from}..{to}");
                loopType = "Int";
            }
            else if (IsArray(from))
            {
                loopType = ElementType(from);
            }
            else
            {
                if (from != UNKNOWN)
                    Error(6, $"for loop needs a range (a..b) or an Array, but found {from}");
                loopType = UNKNOWN;
            }

            forcounter++;
            PushScope(CurrentScope + ".for" + forcounter);
            Declare(Lexeme(fname), loopType, "variable");
            loopDepth++;
            AnalyzeStatements(Child(Child(node, 4), 1));
            loopDepth--;
            PopScope();
        }

        void checkclassname(Node node)
        {
            string name = Lexeme(node);
            if (name == null) return;

            Symbol found = Lookupsympol(name, CurrentScope);
            if (found == null || found.Kind != "class")
            {
                Error(2, $"'{name}' is not a declared class");
            }
        }

        void checkusage(Node node)
        {
            string name = Lexeme(node);
            if (name == null) return;

            if (Lookupsympol(name, CurrentScope) == null)
            {
                ReportUndeclared(name, "Variable");
            }
        }

        void Analyze(Node node)
        {
            if (node == null) return;

            if (node.Name == "Statement")
                AnalyzeStatement(node);
            else if (node.Name == "ClassDecl" && declared.ContainsKey(node))
                analyzeclass(node);
            else if (node.Name == "DeclTail")
            {
                bool isMain = Name(Child(node, 0)) == "Main";
                analyzefunction(declared[node], isMain ? null : Child(node, 2), Child(node, isMain ? 5 : 6));
            }
        }

        void AnalyzeStatements(Node statements)
        {
            foreach (Node st in Items(statements))
                AnalyzeStatement(st);
        }

        void AnalyzeBlock(Node block, string label)
        {
            PushScope(CurrentScope + "." + label + (++blockCounter));
            AnalyzeStatements(Child(block, 1));
            PopScope();
        }

        void AnalyzeStatement(Node st)
        {
            Node c = Child(st, 0);
            switch (Name(c))
            {
                case "VarDecl":
                    analyzevariable(c, null);
                    break;

                case "Identifier":
                    List<ChainOp> ops = new List<ChainOp>();
                    Flatten(Child(st, 1), ops);
                    if (ops.Count > 0 && ops[ops.Count - 1].Kind == "Assign")
                        AnalyzeAssignment(c, ops);
                    else
                        ResolveChain(c, ops, out _, out _);
                    break;

                case "IfStatement":
                    CheckCondition(Child(c, 1));
                    AnalyzeBlock(Child(c, 2), "if");
                    if (Child(c, 3) != null) AnalyzeBlock(Child(Child(c, 3), 1), "else");
                    break;

                case "WhileStatement":
                    CheckCondition(Child(c, 1));
                    loopDepth++;
                    AnalyzeBlock(Child(c, 2), "while");
                    loopDepth--;
                    break;

                case "ForStatement":
                    analyzefor(c);
                    break;

                case "ReturnStatement":
                    AnalyzeReturn(Child(c, 1));
                    break;

                case "PrintStatement":
                    CheckOutput(Child(c, 2));
                    break;

                case "BreakStatement":
                case "ContinueStatement":
                    if (loopDepth == 0)
                        Error(9, $"'{(c.Name == "BreakStatement" ? "break" : "continue")}' can only be used inside a loop");
                    break;
            }
        }

        void SplitVarDecl(Node vd, out bool isVal, out string name, out Node typeNode, out Node valueNode)
        {
            isVal = Name(Child(vd, 0)) == "Val";
            name = Lexeme(Child(vd, 1));
            if (isVal)
            {
                typeNode = Child(vd, 3);
                valueNode = Child(vd, 5);
                return;
            }
            Node tail = Child(vd, 2);
            bool typed = Name(Child(tail, 0)) == "Colon";
            typeNode = typed ? Child(tail, 1) : null;
            valueNode = typed ? Child(Child(tail, 2), 1) : Child(tail, 1);
        }

        string InferType(string name, string valueType)
        {
            if (valueType == "Void")
                Error(3, $"Cannot infer the type of '{name}': the function returns Void");
            else if (valueType == "Null")
                Error(3, $"Cannot infer the type of '{name}' from null; write its type");
            else
                return valueType ?? UNKNOWN;
            return UNKNOWN;
        }

        void AnalyzeAssignment(Node idNode, List<ChainOp> ops)
        {
            Node valueNode = ops[ops.Count - 1].Arg;
            List<ChainOp> target = ops.GetRange(0, ops.Count - 1);
            string text = "'" + ChainText(idNode, target) + "'";
            bool input = IsInput(valueNode);
            int rule = input ? 5 : 3;

            ioContext = input ? "input()" : null;
            string type = ResolveChain(idNode, target, out Symbol sym, out bool assignable);
            ioContext = null;

            if (!assignable)
                Error(rule, $"{text} cannot be assigned a value");
            else if (sym != null && sym.IsConstant)
                Error(rule, $"Cannot assign to constant {text} (declared with val)");

            string valueType = AssignValueType(valueNode, type, text);
            if (assignable)
                CheckAssign(type, valueType, text, rule);
        }

        bool IsInput(Node assignValue) => Name(Child(assignValue, 0)) == "Input";

        string AssignValueType(Node valueNode, string targetType, string targetText)
        {
            if (!IsInput(valueNode))
                return ExprType(Child(valueNode, 0));
            if (targetType != null && targetType != UNKNOWN && !IsPrimitive(targetType))
                Error(5, $"input() can only be stored in Int, Float, String, Char or Bool, but {targetText} is {targetType}");
            return targetType ?? "String";
        }

        void CheckAssign(string targetType, string valueType, string targetText, int rule)
        {
            if (valueType == "Void")
                Error(rule, $"Cannot assign to {targetText}: the function returns Void");
            else if (!IsAssignable(targetType, valueType))
                Error(rule, $"Type mismatch: cannot assign {valueType} to {targetText} of type {targetType}");
        }

        void AnalyzeReturn(Node expr)
        {
            string t = ExprType(expr);
            if (currentFunction == null)
                Error(7, "'return' can only be used inside a function");
            else if (currentFunction.Kind == "constructor")
                Error(7, "A constructor (init) cannot return a value");
            else if (currentFunction.Type == "Void")
                Error(7, $"Function '{currentFunction.Name}' is Void and cannot return a value");
            else if (t == "Void" || !IsAssignable(currentFunction.Type, t))
                Error(7, $"Function '{currentFunction.Name}' must return {currentFunction.Type}, but returns {t}");
        }

        void CheckCondition(Node cond)
        {
            string l = ExprType(Child(cond, 0));
            Node rel = Child(cond, 1);
            if (rel == null || rel.Children.Count == 0)
            {
                if (l != "Bool" && l != UNKNOWN)
                    Error(6, $"Condition must be Bool, but found {l}");
                return;
            }
            string op = Lexeme(Child(Child(rel, 0), 0));
            string r = ExprType(Child(rel, 1));
            if (l == UNKNOWN || r == UNKNOWN) return;

            bool ok;
            if (op == "==" || op == "!=")
                ok = (l == r && l != "Void") || (IsNumeric(l) && IsNumeric(r))
                     || (l == "Null" && IsReference(r)) || (r == "Null" && IsReference(l));
            else
                ok = (IsNumeric(l) && IsNumeric(r)) || (l == "Char" && r == "Char");
            if (!ok)
                Error(6, $"Cannot compare {l} {op} {r}");
        }

        void CheckOutput(Node expr)
        {
            ioContext = "print()";
            string t = ExprType(expr);
            ioContext = null;
            if (t == "Void")
                Error(5, "print() needs a value, but the function returns Void");
            else if (t != UNKNOWN && !IsPrimitive(t))
                Error(5, $"print() can only print Int, Float, String, Char or Bool values, not {t}");
        }

        string ExprType(Node e)
        {
            if (e == null) return UNKNOWN;
            string t = TermType(Child(e, 0));
            for (Node rest = Child(e, 1); rest != null && rest.Children.Count > 0; rest = Child(rest, 2))
                t = BinaryType(Lexeme(Child(Child(rest, 0), 0)), t, TermType(Child(rest, 1)));
            return t;
        }

        string TermType(Node term)
        {
            string t = FactorType(Child(term, 0));
            for (Node rest = Child(term, 1); rest != null && rest.Children.Count > 0; rest = Child(rest, 2))
                t = BinaryType(Lexeme(Child(Child(rest, 0), 0)), t, FactorType(Child(rest, 1)));
            return t;
        }

        string BinaryType(string op, string l, string r)
        {
            if (l == UNKNOWN || r == UNKNOWN) return UNKNOWN;
            if (l == "Void" || r == "Void")
            {
                Error(4, $"A function that returns Void cannot be used with '{op}'");
                return UNKNOWN;
            }
            if (op == "+" && (l == "String" || r == "String") && IsPrimitive(l) && IsPrimitive(r))
                return "String";
            if (IsNumeric(l) && IsNumeric(r))
                return l == "Float" || r == "Float" ? "Float" : "Int";
            Error(4, $"Operator '{op}' cannot be applied to {l} and {r}");
            return UNKNOWN;
        }

        string FactorType(Node f)
        {
            Node c = Child(f, 0);
            switch (Name(c))
            {
                case "Literal": return LiteralType(Name(Child(c, 0)));
                case "MinusOp": return LiteralType(Name(Child(Child(f, 1), 0)));
                case "LParanthesis": return ExprType(Child(f, 1));
                case "LBracket": return ArrayLiteralType(Child(f, 1));
                case "New": return NewObjectType(Lexeme(Child(f, 1)), Child(f, 3));
                case "Identifier":
                    List<ChainOp> ops = new List<ChainOp>();
                    Flatten(Child(f, 1), ops);
                    return ResolveChain(c, ops, out _, out _);
            }
            return UNKNOWN;
        }

        string LiteralType(string token)
        {
            switch (token)
            {
                case "IntegerLiteral": return "Int";
                case "FloatLiteral": return "Float";
                case "StringLiteral": return "String";
                case "CharLiteral": return "Char";
                case "True":
                case "False": return "Bool";
                case "Null": return "Null";
            }
            return UNKNOWN;
        }

        string ArrayLiteralType(Node elements)
        {
            string elem = UNKNOWN;
            bool first = true;
            foreach (Node e in Items(elements))
            {
                string t = ExprType(e);
                if (first) { elem = t; first = false; }
                else if (elem == UNKNOWN || t == UNKNOWN) elem = UNKNOWN;
                else if (IsNumeric(elem) && IsNumeric(t)) elem = elem == "Float" || t == "Float" ? "Float" : "Int";
                else if (t != elem)
                {
                    Error(4, $"Array elements must have the same type, found {elem} and {t}");
                    elem = UNKNOWN;
                }
            }
            return "Array<" + elem + ">";
        }

        string NewObjectType(string cls, Node argList)
        {
            if (!IsClassType(cls))
            {
                ReportUndeclared(cls, "Class");
                ArgTypes(argList);
                return UNKNOWN;
            }
            Symbol ctor = symbolTable.Lookup("init", cls);
            if (ctor != null)
                CheckArguments(ctor, argList, $"constructor of '{cls}'");
            else if (ArgTypes(argList).Count > 0)
                Error(8, $"Class '{cls}' has no constructor (init), so 'new {cls}()' takes no arguments");
            return cls;
        }

        void Flatten(Node n, List<ChainOp> ops)
        {
            if (n == null || n.Children.Count == 0) return;
            if (n.Name == "FactorTail")
            {
                Flatten(Child(n, 0), ops);
                Flatten(Child(n, 1), ops);
                return;
            }
            switch (Name(Child(n, 0)))
            {
                case "Dot": ops.Add(new ChainOp("Field", Child(n, 1))); Flatten(Child(n, 2), ops); break;
                case "LBracket": ops.Add(new ChainOp("Index", Child(n, 1))); Flatten(Child(n, 3), ops); break;
                case "LParanthesis": ops.Add(new ChainOp("Call", Child(n, 1))); Flatten(Child(n, 3), ops); break;
                case "AssignOp": ops.Add(new ChainOp("Assign", Child(n, 1))); break;
            }
        }

        string ResolveChain(Node idNode, List<ChainOp> ops, out Symbol target, out bool assignable)
        {
            string name = Lexeme(idNode);
            string type;
            int i = 0;
            if (ops.Count > 0 && ops[0].Kind == "Call")
            {
                type = CheckFunctionCall(name, ops[0].Arg);
                target = null;
                assignable = false;
                i = 1;
            }
            else
            {
                target = LookupValue(name);
                type = target == null ? UNKNOWN : target.Type;
                assignable = true;
            }

            for (; i < ops.Count; i++)
            {
                ChainOp op = ops[i];
                if (op.Kind == "Field")
                {
                    bool isCall = i + 1 < ops.Count && ops[i + 1].Kind == "Call";
                    Node args = isCall ? ops[++i].Arg : null;
                    type = MemberType(type, Lexeme(op.Arg), isCall, args, out target);
                    assignable = !isCall && (target != null || type == UNKNOWN);
                }
                else if (op.Kind == "Index")
                {
                    type = IndexType(type, op.Arg);
                    target = null;
                    assignable = true;
                }
                else
                {
                    ArgTypes(op.Arg);
                    if (type != UNKNOWN) Error(4, $"A value of type {type} cannot be called like a function");
                    type = UNKNOWN;
                    target = null;
                    assignable = false;
                }
            }
            return type;
        }

        Symbol LookupValue(string name)
        {
            Symbol s = Lookupsympol(name, CurrentScope);
            if (s == null)
                ReportUndeclared(name, "Variable");
            else if (s.Kind == "class")
                Error(4, $"Class '{name}' is not a value; create an object with new {name}(...)");
            else if (s.IsCallable)
                Error(4, $"Function '{name}' must be called with ( )");
            else
                return s;
            return null;
        }

        string CheckFunctionCall(string name, Node argList)
        {
            Symbol f = Lookupsympol(name, CurrentScope);
            if (f == null)
                ReportUndeclared(name, "Function");
            else if (f.Kind == "class")
                Error(2, $"'{name}' is a class; create an object with new {name}(...)");
            else if (!f.IsCallable)
                Error(2, $"'{name}' is a {f.Kind}, not a function");
            else
                return CheckArguments(f, argList, $"function '{name}'");
            ArgTypes(argList);
            return UNKNOWN;
        }

        string CheckArguments(Symbol f, Node argList, string what)
        {
            List<string> args = ArgTypes(argList);
            if (args.Count != f.ParameterTypes.Count)
                Error(8, $"{what} expects {f.ParameterTypes.Count} argument(s) but {args.Count} were given");
            else
                for (int i = 0; i < args.Count; i++)
                    if (args[i] == "Void" || !IsAssignable(f.ParameterTypes[i], args[i]))
                        Error(8, $"Argument {i + 1} of {what} must be {f.ParameterTypes[i]}, but {args[i]} was given");
            return f.Type;
        }

        List<string> ArgTypes(Node argList) => Items(Child(argList, 0)).Select(ExprType).ToList();

        string MemberType(string type, string member, bool isCall, Node args, out Symbol target)
        {
            target = null;
            if (type == UNKNOWN)
            {
                ArgTypes(args);
                return UNKNOWN;
            }
            if (IsArray(type) && member == "length" && !isCall)
                return "Int";

            Symbol m = IsClassType(type) ? symbolTable.Lookup(member, type) : null;
            if (!IsClassType(type))
                Error(4, $"{type} has no member '{member}'");
            else if (m == null)
                Error(2, $"Class '{type}' has no member '{member}'");
            else if (isCall && m.Kind != "method")
                Error(4, $"'{type}.{member}' is a {m.Kind}, not a method");
            else if (isCall)
                return CheckArguments(m, args, $"method '{type}.{member}'");
            else if (m.Kind == "method")
                Error(4, $"Method '{type}.{member}' must be called with ( )");
            else
            {
                target = m;
                return m.Type;
            }
            ArgTypes(args);
            return UNKNOWN;
        }

        string IndexType(string type, Node indexExpr)
        {
            string idx = ExprType(indexExpr);
            if (idx != "Int" && idx != UNKNOWN)
                Error(4, $"Array index must be Int, but found {idx}");
            if (type == UNKNOWN) return UNKNOWN;
            if (IsArray(type)) return ElementType(type);
            Error(4, $"{type} is not an array and cannot be indexed");
            return UNKNOWN;
        }

        void ReportUndeclared(string name, string what)
        {
            if (name == null) return;
            Symbol hidden = symbolTable.Symbols.FirstOrDefault(s => s.Name == name);
            if (hidden != null)
                Error(9, $"'{name}' is not accessible here; it is declared in scope '{hidden.Scope}'");
            else if (ioContext != null)
                Error(5, $"{ioContext} uses undeclared identifier '{name}'");
            else
                Error(2, $"{what} '{name}' is not declared");
        }

        string ChainText(Node idNode, List<ChainOp> ops)
        {
            string text = Lexeme(idNode);
            foreach (ChainOp op in ops)
                text += op.Kind == "Field" ? "." + Lexeme(op.Arg) : op.Kind == "Index" ? "[...]" : "(...)";
            return text;
        }

        string TypeOf(Node datatype, int rule)
        {
            Node c = Child(datatype, 0);
            if (c == null) return UNKNOWN;
            if (c.Name == "Array") return "Array<" + TypeOf(Child(datatype, 2), rule) + ">";
            if (c.Name != "Identifier") return c.Name;
            string cls = Lexeme(c);
            if (IsClassType(cls)) return cls;
            Error(rule, $"Type '{cls}' is not a declared class");
            return UNKNOWN;
        }

        string ReturnTypeOf(Node returnType)
        {
            Node c = Child(returnType, 0);
            return Name(c) == "Void" ? "Void" : TypeOf(c, 7);
        }

        bool IsAssignable(string target, string value)
        {
            if (target == UNKNOWN || value == UNKNOWN || target == value) return true;
            if (target == "Float" && value == "Int") return true;
            if (value == "Null") return IsReference(target);
            if (IsArray(target) && IsArray(value)) return IsAssignable(ElementType(target), ElementType(value));
            return false;
        }

        bool IsNumeric(string t) => t == "Int" || t == "Float";
        bool IsPrimitive(string t) => IsNumeric(t) || t == "String" || t == "Char" || t == "Bool";
        bool IsArray(string t) => t != null && t.StartsWith("Array<");
        string ElementType(string arrayType) => arrayType.Substring(6, arrayType.Length - 7);
        bool IsReference(string t) => t == "String" || t == "Null" || IsArray(t) || IsClassType(t);

        bool IsClassType(string t)
        {
            Symbol s = symbolTable.Lookup(t, "Global");
            return s != null && s.Kind == "class";
        }

        void PushScope(string name)
        {
            scopes.Add(name);
            CurrentScope = name;
        }

        void PopScope()
        {
            scopes.RemoveAt(scopes.Count - 1);
            CurrentScope = scopes[scopes.Count - 1];
        }

        Symbol Declare(string name, string type, string kind, int rule = 1)
        {
            Symbol s = new Symbol(name, type, kind, CurrentScope);
            if (name == null) return s;
            Symbol old = symbolTable.Lookup(name, CurrentScope);
            if (old != null)
                Error(rule, $"'{name}' is already declared in scope '{CurrentScope}' (as {old.Kind})");
            else
                symbolTable.Add(s);
            return s;
        }

        void Error(int rule, string message)
        {
            Errors.Error_List.Add($"Semantic Error [Rule {rule} - {errorTypes[rule]}] in '{CurrentScope}': {message}");
        }

        static Node Child(Node n, int i) => n != null && i < n.Children.Count ? n.Children[i] : null;
        static string Name(Node n) => n == null ? "" : n.Name;
        static string Lexeme(Node n) => n?.lexeme;

        static List<Node> Items(Node list)
        {
            List<Node> items = new List<Node>();
            Node n = list;
            while (n != null && n.Children.Count > 0)
            {
                int i = Name(Child(n, 0)) == "Comma" ? 1 : 0;
                if (Child(n, i) != null) items.Add(Child(n, i));
                n = Child(n, i + 1);
            }
            return items;
        }
    }
}