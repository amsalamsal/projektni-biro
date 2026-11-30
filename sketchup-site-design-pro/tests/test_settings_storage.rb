# frozen_string_literal: true

require_relative 'test_helper'
require_relative 'support/fake_sketchup'
require_relative 'support/fake_ui'
$LOAD_PATH.unshift(File.join(__dir__, 'support', 'stubs'))
require File.join(SdpTest::ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'main')

# The SketchUp defaults evaluate the stored text as Ruby: values with quotes must survive, and an old value in the
# earlier JSON format must not stop the extension from loading (SketchUp 2026: "Some Extensions Failed to Load").
class TestSettingsStorage < Minitest::Test
  include SdpTest

  def test_values_with_quotes_come_back
    Settings.set('updatesSkip', '0.3.4 "test"')
    assert_equal '0.3.4 "test"', Settings.get('updatesSkip')
    Settings.set('componentMappings', 'a.b' => 'C:\\Modeli\\klupa "x".skp')
    assert_equal({ 'a.b' => 'C:\\Modeli\\klupa "x".skp' }, Settings.get('componentMappings'))
    Settings.write_text('lastPackage', 'C:\\Users\\a\\Desktop\\Saobraćajnice.sdpkg')
    assert_equal 'C:\\Users\\a\\Desktop\\Saobraćajnice.sdpkg', Settings.read_text('lastPackage')
  end

  def test_an_old_unreadable_value_gives_the_default
    Sketchup.write_default(Settings::SECTION, 'updatesLastCheck', '{"v":1796039585}')
    assert_equal 0, Settings.get('updatesLastCheck')
    assert_nil Settings.read_text('updatesLastCheck')
    Settings.set('updatesLastCheck', 1796039585)
    assert_equal 1796039585, Settings.get('updatesLastCheck')
  end

  def test_the_extension_loads_with_an_old_value
    Sketchup.write_default(Settings::SECTION, 'updates', '{"v":"ask"}')
    assert_equal 'ask', Updater.mode
    Updater.start # no Sketchup::Http here: nothing happens, nothing raises
  end
end
