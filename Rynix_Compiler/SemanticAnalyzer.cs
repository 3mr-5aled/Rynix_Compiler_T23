using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Rynix_Compiler
{

    public class Symbol // You can change this part for Rynix
    {
        public string Name;
        public string Type;
        public string Kind;
        public string Scope;
        
        public Symbol(string name, string type, string kind, string scope) // You can change this part for Rynix
        {
            Name = name;
            Type = type;
            Kind = kind;
            Scope = scope;
        }
    }
    public class SymbolTable // You can change this part for Rynix (e.g. check scope)
    {
        public List<Symbol> Symbols = new List<Symbol>();

        public bool Exists(string name, string CurrentScope)
        {   // check whether the table has the given name (variable or procedure)
            return Symbols.Any(s => s.Name == name && s.Scope == CurrentScope);
        }

        public void Add(Symbol symbol)
        {   // add new symbol (variable or procedure)
            Symbols.Add(symbol);
        }

        public Symbol Lookup(string name, string CurrentScope)
        {   // return the first element with this value or default element
            return Symbols.FirstOrDefault(s => s.Name == name && s.Scope == CurrentScope);
        }
    }
    public class SemanticAnalyzer
    {
        public SymbolTable symbolTable = new SymbolTable();
        public string CurrentScope = "Global"; // keep up with your scope (global, specific function, class name, etc...)
        public void StartSemanticAnalysis(Node root) 
        {
            // write you code here.
            symbolTable = new SymbolTable();
            Analyze(root);
        }
        // Add any required functions for tree traverse
        
        void Analyze(Node node)
        {
            // write your code here and add any additional functions you need
        }

        

    }
    

}
