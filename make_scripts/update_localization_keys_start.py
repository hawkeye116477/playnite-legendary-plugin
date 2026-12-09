#!/usr/bin/env python
# pylint: disable=C0103
"""Update Localization Keys (LOC class)"""
import os
import importlib.util

pj = os.path.join
pn = os.path.normpath

this_script_path = os.path.dirname(os.path.realpath(__file__))
main_path = pn(this_script_path+"/..")
update_localization_keys_script_path = pn(pj(main_path, '..', "playnite-common-plugin", "make_scripts", "update_localization_keys.py"))

spec = importlib.util.spec_from_file_location("update_localization_keys", update_localization_keys_script_path)
update_localization_keys_script = importlib.util.module_from_spec(spec)
spec.loader.exec_module(update_localization_keys_script)
update_localization_keys_script.update_localization_keys(main_path)
