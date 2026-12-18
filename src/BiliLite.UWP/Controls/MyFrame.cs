using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.UI.Xaml.Controls;

namespace BiliLite.Controls
{
    public class MyFrame:Frame
    {
        public string PageId { get; set; }

        public event EventHandler ClosedPage;
        public Action CaptureClose()
        {
            var handlers = ClosedPage;
            return () => handlers?.Invoke(this, EventArgs.Empty);
        }
        public void Close() => CaptureClose()();

    }
}
