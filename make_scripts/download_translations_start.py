import os
import load_module

pj = os.path.join
pn = os.path.normpath

this_script_path = os.path.dirname(os.path.realpath(__file__))
main_path = pn(this_script_path+"/..")

download_translations_script = load_module.load_module(pn(pj(main_path, "third_party", "playnite-common-plugin", "make_scripts", "download_translations.py")))
download_translations_script.download_translations(main_path, "legendary", "common")
