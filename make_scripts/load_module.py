import importlib.util
import os

def load_module(source):
    module_name = os.path.basename(source)
    spec = importlib.util.spec_from_file_location(module_name, source)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module
