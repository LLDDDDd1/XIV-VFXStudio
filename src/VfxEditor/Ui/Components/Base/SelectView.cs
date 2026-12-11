using System.Collections.Generic;

namespace VfxEditor.Ui.Components.Base {
    public class SelectView<T> where T : class {
        public readonly string Id;
        public readonly List<T> Items;

        protected T Selected = null;
        /// <summary>standalone: the item picked, for code outside the view.</summary>
        public T Chosen { get => Selected; set => Selected = value; }

        public SelectView( string id, List<T> items ) {
            Id = id;
            Items = items;
        }

        public T GetSelected() => Selected;

        public virtual void SetSelected( T selected ) {
            Selected = selected;
        }

        public virtual void ClearSelected() {
            Selected = null;
        }

        public virtual string GetText( T item, int idx ) => $"{Id} {idx}";
    }
}
