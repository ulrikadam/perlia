# Starts the program that the model wrote, inside the closed box of Python.cs or without it, and keeps what it shows: charts and pictures.
# matplotlib loads this file too, as its backend. Python.cs installs it under the name perlia.py.
import os
import sys

NAME = "program.py"
HERE = os.getcwd()
OWN = os.environ.get("PERLIA_OWN") or os.path.join(HERE, ".tmp")  # the first one outside of the box, where HERE is the folder of the user
SHOWN = os.path.join(OWN, "shown")
MOST = 8  # shown by one program
# For the names of the months and of the days, in the charts too. pandas garbles them with a UTF-8 locale.
LANGUAGES = {"fr": "French_France.1252", "nl": "Dutch_Netherlands.1252", "de": "German_Germany.1252", "es": "Spanish_Spain.1252"}

STYLE = """
figure.figsize: 9, 5.2
figure.dpi: 110
savefig.dpi: 160
figure.constrained_layout.use: True
figure.constrained_layout.h_pad: 0.12
figure.constrained_layout.w_pad: 0.12
font.family: Segoe UI, DejaVu Sans
font.size: 11
axes.titlesize: 14
axes.titleweight: bold
axes.titlelocation: left
axes.titlepad: 12
axes.titlecolor: 191919
axes.labelcolor: 666666
axes.edgecolor: b4b4b4
axes.spines.top: False
axes.spines.right: False
axes.grid: True
axes.grid.axis: y
axes.axisbelow: True
grid.color: e6e6e6
xtick.color: b4b4b4
ytick.color: b4b4b4
xtick.labelcolor: 666666
ytick.labelcolor: 666666
lines.linewidth: 2
legend.frameon: False
axes.prop_cycle: cycler('color', ['257de0', 'f47230', '00b894', 'f2a600', 'ee7fac', '008a17', '6a4ce2', 'ec4647'])
"""


def keep(save, title):
    os.makedirs(SHOWN, exist_ok=True)
    number = len(os.listdir(SHOWN)) // 2 + 1
    if number > MOST:
        return
    save(os.path.join(SHOWN, "%02d.png" % number))
    with open(os.path.join(SHOWN, "%02d.txt" % number), "w", encoding="utf-8") as file:
        file.write(title)


# ---- matplotlib ----

def __getattr__(name):
    if name in ("FigureCanvas", "FigureManager"):
        make_backend()
        return globals()[name]
    raise AttributeError(name)


def make_backend():
    from matplotlib._pylab_helpers import Gcf
    from matplotlib.backend_bases import FigureManagerBase
    from matplotlib.backends.backend_agg import FigureCanvasAgg
    from matplotlib.figure import Figure

    save = Figure.savefig

    def savefig(self, *arguments, **options):
        self.saved = True
        return save(self, *arguments, **options)

    def show(figure):
        titles = [figure.get_suptitle()] + [axes.get_title(place) for axes in figure.axes for place in ("left", "center", "right")]
        keep(lambda path: save(figure, path), next((title for title in titles if title), ""))

    class Manager(FigureManagerBase):
        def show(self):
            show(self.canvas.figure)

        @classmethod
        def pyplot_show(cls, *, block=None):
            for manager in Gcf.get_all_fig_managers():
                show(manager.canvas.figure)
            Gcf.destroy_all()

        # The charts of a program that forgot to show them, or to write them in a file.
        @classmethod
        def finish(cls):
            for manager in Gcf.get_all_fig_managers():
                if not getattr(manager.canvas.figure, "saved", False):
                    show(manager.canvas.figure)

    class Canvas(FigureCanvasAgg):
        manager_class = Manager

    Figure.savefig = savefig
    globals().update(FigureCanvas=Canvas, FigureManager=Manager)


# ---- The program ----

# New workbooks have narrow columns, which hide the names, the amounts and the dates.
def widen_columns():
    from openpyxl.reader.excel import ExcelReader
    from openpyxl.utils import get_column_letter
    from openpyxl.workbook import Workbook

    read, save = ExcelReader.read, Workbook.save

    def reading(self):
        read(self)
        self.wb.opened = True

    def width(cell):
        value = cell.value
        if isinstance(value, (int, float)):
            return len("{:,.2f}".format(value)) + 4  # and a currency
        return len(str(value)) + 3 if value is not None else 0

    def saving(self, path):
        for sheet in self.worksheets if not (self.write_only or getattr(self, "opened", False)) else ():
            if sheet.column_dimensions:
                continue  # the program chose them
            for number, cells in enumerate(sheet.iter_cols(max_row=1000), 1):
                sheet.column_dimensions[get_column_letter(number)].width = min(max(8, *(width(cell) for cell in cells if cell.coordinate not in sheet.merged_cells)), 60)
        save(self, path)

    ExcelReader.read, Workbook.save = reading, saving


def adapt(source):
    # With this mode, Python closes the folder to everyone but the owner: also to the box, which then cannot write in it.
    make = os.mkdir
    os.mkdir = lambda path, mode=0o777, *, dir_fd=None: make(path)
    if os.environ["PERLIA_LANGUAGE"] in LANGUAGES:
        import locale
        locale.setlocale(locale.LC_TIME, LANGUAGES[os.environ["PERLIA_LANGUAGE"]])
    import warnings
    warnings.simplefilter("ignore", DeprecationWarning)
    if "matplotlib" in source:
        warnings.filterwarnings("ignore", "The figure layout has changed to tight")
    if "pandas" in source:
        import pandas
        pandas.set_option("display.width", 160, "display.max_columns", 30)
    if "openpyxl" in source or "excel" in source.lower():
        widen_columns()
    if "PIL" in source:
        from PIL import ImageShow

        class Viewer(ImageShow.Viewer):
            def show(self, image, **options):
                keep(lambda path: (image if image.mode in ("RGB", "RGBA", "L", "P") else image.convert("RGB")).save(path), options.get("title") or "")
                return True

        ImageShow.register(Viewer(), 0)


def run():
    import linecache
    import traceback
    import types

    sys.stdout.reconfigure(line_buffering=True, errors="replace")
    if not os.environ.get("PERLIA_ALONE"):  # what runs without a question takes no module from the folder
        sys.path.append(HERE)
    sys.argv = [NAME]
    with open(os.path.join(OWN, NAME), encoding="utf-8") as file:
        source = file.read()
    main = types.ModuleType("__main__")
    main.__file__ = NAME
    sys.modules["perlia"], sys.modules["__main__"] = sys.modules["__main__"], main
    linecache.cache[NAME] = (len(source), None, source.splitlines(True), NAME)  # for the lines told with an error
    try:
        program = compile(source, NAME, "exec")
        adapt(source)
        exec(program, main.__dict__)
        if "FigureManager" in globals():
            FigureManager.finish()
    except Exception as error:
        trace = error.__traceback__
        while trace and trace.tb_frame.f_code.co_filename == __file__:
            trace = trace.tb_next
        sys.stdout.flush()
        traceback.print_exception(type(error), error, trace)
        sys.exit(1)


# Once, after the installation: tries everything, and lets matplotlib look for the fonts, which takes seconds.
def prepare():
    with open(os.path.join(os.environ["MPLCONFIGDIR"], "matplotlibrc"), "w") as file:
        file.write(STYLE)
    import numpy, openpyxl, pandas, pypdf, PIL.Image  # noqa: E401, F401
    import matplotlib.pyplot as plot

    axes = plot.subplots()[1]
    axes.plot(numpy.arange(3))
    axes.set_title("é")
    plot.show()
    print("ready")


if __name__ == "__main__":
    prepare() if sys.argv[1:] == ["prepare"] else run()
