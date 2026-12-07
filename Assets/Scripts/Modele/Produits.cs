using System;
using System.Collections.Generic;

namespace Entrepot.Modele
{
    /// <summary>Catégories de produits high-tech préparés dans les cartons.</summary>
    public enum ProductType { Smartphone, Ordinateur, Tablette, Audio, Ecran, Accessoire }

    /// <summary>Un article (une unité prélevée dans un bac source).</summary>
    [Serializable]
    public sealed class Product
    {
        public ProductType Type;
        public int Sku;

        public Product(ProductType type, int sku) { Type = type; Sku = sku; }

        /// <summary>Règle provisoire : la catégorie découle de la référence (SKU modulo 6).</summary>
        public static Product FromSku(int sku) =>
            new Product((ProductType)(Math.Abs(sku) % Enum.GetValues(typeof(ProductType)).Length), sku);

        public override string ToString() => $"{Type}#{Sku}";
    }

    public enum OrderState { EnAttente, EnCours, Terminee }

    /// <summary>Commande client : une liste de produits à expédier.</summary>
    [Serializable]
    public sealed class Order
    {
        public int Id;
        public List<Product> OrderedProducts = new List<Product>();
        public OrderState State = OrderState.EnAttente;
        public float CreatedAt;
        public float CompletedAt;

        public override string ToString() => $"Commande {Id} ({string.Join(", ", OrderedProducts)}) - {State}";
    }
}
